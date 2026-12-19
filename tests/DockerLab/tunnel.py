"""Run inside the isolated lab network namespace with two disposable Docker daemons."""
import json
import os
import re
import secrets
import socket
import subprocess as sp
import tempfile
import time
from contextlib import ExitStack
from http.cookiejar import CookieJar
from pathlib import Path
from urllib.request import build_opener, HTTPCookieProcessor, ProxyHandler, Request
from urllib.error import URLError

def check(value, message):
    if not value:
        raise RuntimeError(message)

check(os.geteuid() != 0, 'Run as the unprivileged lab user')
check(not Path('/run/docker.sock').exists() and not Path('/var/run/docker.sock').exists(),
      'The host Docker socket must be hidden')
check(all(n == 'lo' for _, n in socket.if_nameindex()), 'Private loopback-only network required')
os.umask(0o077)
env = os.environ
native = env.get('CORVUS_LAB_NATIVE') == '1'
keys_for_mode = ('HUB_BIN', 'AGENT_BIN') if native else ('HUB_DLL', 'AGENT_DLL')
hub, agent = [str(Path(env[key]).resolve(strict=True)) for key in keys_for_mode]
socks = [Path(env[key].removeprefix('unix://')).resolve(strict=True)
         for key in ('DOCKER_SOCKET', 'DOCKER_SOCKET_B')]
check(all(p.is_socket() and p != Path('/run/docker.sock') for p in socks)
      and not socks[0].samefile(socks[1]), 'Two distinct disposable sockets required')
root = Path(env['LAB_DIR']).resolve()
root.mkdir(exist_ok=True, parents=True)
temp_dir = tempfile.TemporaryDirectory(prefix='lab-tunnel-', dir=root)
work = Path(temp_dir.name)
print('Work directory', work, flush=True)
base = {k: v for k, v in env.items() if k.startswith('DOTNET_') or k in ('LANG','PATH','LD_LIBRARY_PATH')}
base['HOME'] = str(work)
with socket.socket() as listener:
    listener.bind(('127.0.0.1', 0))
    port = str(listener.getsockname()[1])
url = 'http://127.0.0.1:' + port
client = build_opener(ProxyHandler({}), HTTPCookieProcessor(CookieJar()))
password = secrets.token_urlsafe(30)
name = 'lab-tunnel-' + secrets.token_hex(6)
image = 'localhost:5000/lab/app:latest'
systems = '/api/v1/systems/'
ids, nodes, keys = [], [], []

def docker(i, *args):
    return sp.check_output(['docker','--host','unix://' + str(socks[i]), *args],
                           env=base, cwd=work, timeout=35, text=True).strip()

def stop(proc):
    if proc.poll() is None:
        proc.terminate()
        try:
            proc.wait(8)
        except sp.TimeoutExpired:
            proc.kill()
            proc.wait()

def launch(label, dll, sock, **settings):
    path = work / label
    path.mkdir(exist_ok=True)
    with (path/'console.log').open('ab') as log:
        cmd = [dll] if native else [env.get('DOTNET','dotnet'), dll]
        proc = sp.Popen(cmd, cwd=path,
                        env=dict(base, TMPDIR=str(path), DOCKER_SOCKET=str(sock), **settings),
                        stdout=log, stderr=sp.STDOUT)
    cleanup.callback(stop, proc)
    return proc

def api(path, body=None, target=None, method=None):
    data = None if body is None else json.dumps(body).encode()
    headers = {'Content-Type':'application/json', 'Origin':url}
    if target is not None:
        headers['X-System-Id'] = nodes[target]
    with client.open(Request(url+path, data, headers, method=method), timeout=25) as response:
        return json.load(response)

def wait(label, test, timeout=35):
    end = time.monotonic() + timeout
    while not test():
        check(time.monotonic() < end, label + ' timed out')
        time.sleep(.4)
    print('PASS', label, flush=True)

def start_hub():
    proc = launch('hub', hub, socks[1], CORVUS_PORT=port,
                  CORVUS_DATA_DIR=str(work/'db'), CORVUS_AUTH_ENABLED='true')
    def ready():
        check(proc.poll() is None, 'Hub exited')
        try:
            return api('/api/auth/status')['authEnabled']
        except URLError:
            return False
    wait('Hub available', ready)
    account = dict(username='labadmin', password=password)
    if api('/api/setup/status')['needsClaim']:
        cmd = [hub] if native else [env.get('DOTNET','dotnet'), hub]
        code = sp.check_output([*cmd,'--setup-code'], cwd=work/'hub', text=True,
                               env=dict(base, CORVUS_DATA_DIR=str(work/'db'))).strip()
        api('/api/setup/claim', dict(account, code=code))
    check(api('/api/auth/login', account)['success'], 'Login')
    state = api('/api/setup/status')
    if state['inProgress']:
        for step in (3,4,5):
            state = api('/api/setup/policy',dict(step=step, revision=state['revision'],
                        policy=state['policy']),method='PUT')
        api('/api/setup/complete', dict(revision=state['revision']))
    logs = api('/api/activity-logs/?page=1&limit=5&category=auth&search=labadmin&systemId=local-host')
    check(isinstance(logs.get('items', logs.get('Items')), list), 'Activity page is missing')
    print('PASS authenticated activity-log filters', flush=True)
    return proc

def start_agent(i):
    return launch('agent'+str(i), agent, socks[i], CORVUS_HUB_URL=url, CORVUS_NODE_KEY=keys[i],
                  CORVUS_ALLOW_TERMINAL='true' if i == 0 else 'false')

def inventory(i, state='running'):
    detail = api(systems+nodes[i])
    if detail['system']['status'] != 'online' or detail.get('latestPoint') is None:
        return False
    items = api(systems+nodes[i]+'/containers')
    mapped = api('/api/containers/?systemId='+nodes[i])
    return (any(x['containerId']==ids[i] and x['state']==state for x in items)
            and any(x['Id']==ids[i] and x['State']==state for x in mapped)
            and not any(x['Id']==ids[1-i] for x in mapped)
            and not any(x['containerId']==ids[1-i] for x in items))

def audit_matches():
    query = '/api/activity-logs/?page=1&limit=10&category=container&search=labadmin&systemId='
    def matching(i):
        result = api(query + nodes[i])
        rows = result.get('items', result.get('Items'))
        return [x for x in rows if x.get('actionType', x.get('ActionType')) == 'container_start'
                and x.get('targetResource', x.get('TargetResource')) == ids[0][:12]]
    rows = matching(0)
    if not rows:
        return False
    check(len(rows) == 1 and not matching(1), 'Activity filter mixed agent targets')
    return True

def verify(a,b):
    states = [docker(i,'inspect','--format','{{.State.Status}}',ids[i]) for i in range(2)]
    check(states == [a,b], f'Unexpected daemon states {states}')

def command(i, action, success=True):
    result = api(systems+nodes[i]+'/containers/'+name+'/'+action, {})
    if not success:
        check(result.get('message')=='System is offline or tunnel is closed.', 'Expected offline RPC')
    check(result['success'] is success, f'{i} {action} unexpected response {result}')

for i, key in enumerate(('CORVUS_LAB_ROOT', 'CORVUS_LAB_ROOT_B')):
    expected = env[key]
    check(Path(expected).is_absolute() and expected not in ('/', '/var/lib/docker') and
          docker(i, 'info', '--format', '{{.DockerRootDir}}') == expected,
          'Unexpected Docker data root')
check(env['CORVUS_LAB_ROOT'] != env['CORVUS_LAB_ROOT_B'], 'Two data roots required')
with ExitStack() as cleanup:
    for i in range(2):
        cid = docker(i,'create','--pull=never','--network','none','--name',name,
                     '--stop-timeout','1','--entrypoint','/bin/sh',image,'-c','exec sleep 600')
        check(re.fullmatch('[a-f0-9]{64}',cid), 'Invalid container ID')
        cleanup.callback(docker,i,'rm','-f',cid)
        ids.append(cid)
        docker(i,'start',cid)
    server = start_hub()
    for i in range(2):
        result = api(systems,{'name':name+'-'+str(i)})
        nodes.append(result['system']['id'])
        keys.append(result['nodeKey'])
    agents = [start_agent(i) for i in range(2)]
    wait('Two live inventories with disjoint IDs', lambda: inventory(0) and inventory(1))
    fields = set(('timestampUnixSeconds cpuPercent cpuCores ramUsedBytes ramTotalBytes '
                  'diskUsedBytes diskTotalBytes netRxBytesSec netTxBytesSec '
                  'loadAvg1m loadAvg5m loadAvg15m').split())
    points = [api(systems+node)['latestPoint'] for node in nodes]
    print('latestPoint fields', [sorted(p) for p in points], flush=True)
    check(api('/api/containers/'+ids[0]+'/stats',target=0)['containerId']==ids[0], 'Stats')
    command(0,'stop')
    verify('exited','running')
    wait('A stopped, B unaffected', lambda: inventory(0,'exited') and inventory(1))
    check(api('/api/containers/'+ids[0]+'/start',{},target=0)['success'], 'Start by header')
    verify('running','running')
    wait('Matching activity on A only', audit_matches)
    stop(agents[0])
    wait('A disconnected',lambda: api(systems+nodes[0])['system']['status']!='online')
    check(any(x['Id']==ids[1] for x in api('/api/containers/?systemId=local-host')), 'Hub local B')
    command(0,'stop',False)
    verify('running','running')
    print('PASS offline A cannot stop same-name Hub container', flush=True)
    command(1,'stop')
    verify('running','exited')
    agents[0] = start_agent(0)
    wait('A reconnected and B stopped',lambda: inventory(0) and inventory(1,'exited'))
    stop(server)
    server = start_hub()
    wait('Both agents reconnected after Hub restart',
         lambda: inventory(0) and inventory(1,'exited') and all(p.poll() is None for p in agents))
    wait('Activity retained across Hub restart', audit_matches)
    command(1,'start')
    command(0,'stop')
    verify('exited','running')
    wait('Live RPC after reconnect',lambda: inventory(0,'exited') and inventory(1))
    # Run MCP writes after the existing single-activity assertions.
    command(0,'start')
    verify('running','running')
    state = api('/api/setup/status')
    check(api('/api/setup/checks')['docker'], 'Local Docker not available')
    for enabled in (True, False):
        state = api('/api/setup/policy',dict(step=4, revision=state['revision'],
                    policy=dict(state['policy'], docker=enabled)),method='PUT')
        check(state['step']==6 and state['policy']['docker']==enabled, 'Policy not persisted')
    print('PASS real Docker permission on and off', flush=True)
    from mcp_check import exercise
    exercise(api, url, nodes, ids, wait, check, verify)
check(all(set(p)==fields and p['timestampUnixSeconds'] > 0 for p in points), 'Incomplete latestPoint')
temp_dir.cleanup()
print('PASS cleanup', flush=True)
