"""Isolated real Hub protocol test. Run after a Release build, with no live credentials."""
import datetime as dt
import http.cookiejar
import json
import os
from pathlib import Path
import secrets
import socket
import subprocess
import sys
import tempfile
import time
import urllib.request
from urllib.error import HTTPError, URLError

DLL = Path(__file__).resolve().parents[2] / 'src/Corvus.Api/bin/Release/net10.0/Corvus.Api.dll'


class Lab:
    def __init__(self, root):
        self.root = Path(root)
        self.secret = secrets.token_urlsafe(32)
        self.admin = urllib.request.build_opener(urllib.request.ProxyHandler({}),
            urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
        self.client = urllib.request.build_opener(urllib.request.ProxyHandler({}))
        with socket.socket() as s:
            s.bind(('127.0.0.1', 0))
            self.port = str(s.getsockname()[1])
        self.url = 'http://127.0.0.1:' + self.port

    def start(self):
        env = {k: v for k, v in os.environ.items() if not k.upper().startswith(('CORVUS_', 'DOCKER_', 'ASPNETCORE_'))}
        env.update(CORVUS_PORT=self.port, CORVUS_LOOPBACK_ONLY='1', CORVUS_AUTH_ENABLED='true',
                   CORVUS_DATA_DIR=str(self.root/'db'), CORVUS_AUTH_USER='labadmin', CORVUS_AUTH_PASS=self.secret,
                   DOCKER_HOST='tcp://127.0.0.1:0', DOCKER_SOCKET=str(self.root/'absent.sock'))
        command = [sys.argv[1]] if len(sys.argv)>1 else ['dotnet', str(DLL)]
        self.log = (self.root/'hub.log').open('wb')
        self.proc = subprocess.Popen(command, cwd=self.root, env=env, stdout=self.log, stderr=subprocess.STDOUT)
        for _ in range(150):
            if self.proc.poll() is not None:
                raise RuntimeError('Hub exited')
            try:
                if self.request('/api/auth/status')['authEnabled']:
                    break
            except URLError:
                time.sleep(.15)
        account = dict(username='labadmin', password=self.secret)
        if self.request('/api/setup/status')['needsClaim']:
            assert not self.request('/api/auth/status')['registrationEnabled']
            self.request('/api/auth/register', account, expected=403)
            self.request('/api/auth/login', account, expected=403)
            code = subprocess.check_output([*command, '--setup-code'], cwd=self.root, env=env, text=True).strip()
            self.request('/api/setup/claim', dict(account, code=code))
            self.request('/api/setup/claim', dict(account, code=code), expected=409)
            assert code.encode() not in (self.root/'hub.log').read_bytes()
        assert self.request('/api/auth/login', account)['success']
        state = self.request('/api/setup/status')
        if state['inProgress']:
            assert state['step']==2 and not any(state['policy'].values())
            assert self.request('/api/setup/checks')['database']
            self.request('/api/setup/policy',dict(revision=1,step=3,policy=dict(state['policy'],docker=True)),
                         method='PUT',expected=422)
            self.request('/api/setup/checks?systemId=node',expected=403)
            self.request('/api/setup/complete',dict(revision=1),expected=409)
            for step in (3,4,5):
                update = dict(revision=state['revision'],step=step,policy=state['policy'])
                state = self.request('/api/setup/policy',update,method='PUT')
                self.request('/api/setup/policy',update,method='PUT',expected=409)
                if step==3:
                    self.stop()
                    self.start_after_resume(command, env, account, state)
            state = self.request('/api/setup/complete',dict(revision=state['revision']))
            assert state['step']==6 and not state['inProgress']
            assert not self.request('/api/mcp/connections')
            edit = dict(step=4,policy=state['policy'],revision=state['revision'])
            assert self.request('/api/setup/policy', edit, method='PUT')['step']==6
            print('PASS claim, restart, revisions and monitor-only setup')
        self.request('/api/v1/systems/local-host/files',{},expected=403)
        self.request('/api/v1/systems/local-host/shell/status',expected=403)
        self.request('/api/v1/systems/local/systemd',expected=403)
        self.request('/api/v1/systems/local-host/tools/control',{},expected=403)
        self.request('/api/containers/example/restart',{},expected=403)
        for group in ('/api/compose/', '/api/v1/compose/'):
            for suffix in ('example', 'example/file'):
                self.request(group + suffix, expected=403)
                self.request(group + suffix, {}, method='PUT', expected=403)
            self.request(group + 'example/deploy', {}, expected=403)

    def start_after_resume(self, command, env, account, state):
        self.log = (self.root/'hub.log').open('ab')
        self.proc = subprocess.Popen(command, cwd=self.root, env=env, stdout=self.log, stderr=subprocess.STDOUT)
        for _ in range(150):
            try:
                if self.request('/api/auth/status')['authEnabled']:
                    break
            except URLError:
                time.sleep(.15)
        assert self.request('/api/auth/login', account)['success']
        assert self.request('/api/setup/status') == state

    def stop(self):
        self.proc.terminate()
        try:
            self.proc.wait(timeout=8)
        except subprocess.TimeoutExpired:
            self.proc.kill()
            self.proc.wait()
        self.log.close()

    def request(self, path, data=None, token=None, method=None, expected=200, origin=None):
        headers = {'Content-Type':'application/json','Origin':origin or self.url,'Accept':'application/json, text/event-stream'}
        if token:
            headers['Authorization'] = 'Bearer ' + token
        req = urllib.request.Request(self.url+path, None if data is None else json.dumps(data).encode(), headers, method=method)
        try:
            res = (self.admin if token is None else self.client).open(req, timeout=20)
        except HTTPError as e:
            if e.code == expected:
                return None
            raise AssertionError((path,e.code)) from e
        with res:
            assert res.status == expected, (path,res.status)
            return json.load(res) if expected==200 else None

    def grant(self, names=(), full=False, approval=False, hub=False):
        return self.request('/api/mcp/connections', dict(name='Acceptance', hub=hub, systemIds=['local-host'],
            fullAccess=full, includeFutureOperations=False, includeFutureSystems=False,
            expiresAt=(dt.datetime.now(dt.timezone.utc)+dt.timedelta(hours=1)).isoformat(),
            permissions=[dict(operation=n, systemId='local-host', resourceId='',approval=approval) for n in names]))

    def rpc(self, token, method, **params):
        reply = self.request('/mcp',dict(jsonrpc='2.0',id=1,method=method,params=params),token)
        assert 'result' in reply, reply.get('error')
        return reply['result']

    def call(self, token, name, fail=False, **args):
        reply = self.rpc(token,'tools/call',name=name,arguments=args)
        body = json.loads(reply['content'][0]['text'])
        assert reply['isError']==fail, (name,body if reply['isError'] else 'unexpected access')
        return body

    def run(self):
        path = '/api/mcp/connections'
        self.request('/mcp',{},expected=401)
        self.request('/mcp',{},'invalid',expected=401)
        g = self.grant(['memory_read'])
        t = g['token']
        self.request('/mcp',{},t,expected=403,origin='https://invalid.example')
        assert self.rpc(t,'initialize',protocolVersion='2025-11-25')['serverInfo']['name']=='corvus'
        self.request('/mcp',dict(jsonrpc='2.0',method='notifications/initialized'),t,expected=202)
        assert [x['name'] for x in self.rpc(t,'tools/list')['tools']]==['memory_read']
        local = dict(systemId='local-host')
        for _ in range(35):
            try:
                if self.request('/api/metrics/latest',expected=200):
                    break
            except AssertionError as e:
                if e.args[0] != ('/api/metrics/latest',404):
                    raise
            time.sleep(.5)
        ram = self.call(t,'memory_read',**local)
        assert set(ram)=={'ramUsedMb','ramTotalMb','recordedAt','stale','agentOffline'}
        self.call(t,'processes_list',True,**local)
        self.call(t,'memory_read',True)
        self.call(t,'memory_read',True,systemId='unknown')
        self.call(t,'memory_read',True,systemId='local-host',url='forbidden')
        print('PASS RAM-only, explicit target and origin')
        pending = self.grant(['memory_read'],approval=True)['token']
        req = self.call(pending,'memory_read',True,**local)
        aid = req['approvalId']
        self.request('/api/mcp/approvals/'+aid+'/approve',{})
        self.call(pending,'memory_read',approvalId=aid,**local)
        self.call(pending,'memory_read',True,approvalId=aid,**local)
        print('PASS single-use approval')
        all_token = self.grant(full=True,hub=True)['token']
        tools = self.rpc(all_token,'tools/list')['tools']
        catalog = self.request('/api/mcp/catalog')
        assert {x['id'] for x in catalog if not x['remoteOnly']} <= {x['name'] for x in tools}
        print('PASS full grant discovery',len(catalog),'operations')
        denied = self.call(all_token, 'files_list', True, body=dict(directory='lab'), **local)
        if 'approvalId' in denied:
            aid = denied['approvalId']
            self.request('/api/mcp/approvals/'+aid+'/approve',{})
            denied = self.call(all_token,'files_list', True, body=dict(directory='lab'),approvalId=aid, **local)
        assert 'setup_denied' in str(denied), denied
        print('PASS local policy applies to full MCP grant')
        self.call(all_token,'users_list')
        self.call(all_token,'system_capabilities',**local)
        self.call(all_token,'incident_create',body=dict(title='Lab',message='Incident',severity='info'))
        assert 'Lab' in str(self.call(all_token,'incidents_list'))
        print('PASS panel route, admin filter and JSON write')
        aid = self.call(all_token,'backup_download',True)['approvalId']
        self.request('/api/mcp/approvals/'+aid+'/approve',{})
        job = self.call(all_token,'backup_download',approvalId=aid)['jobId']
        self.call(t,'job_status',True,jobId=job)
        for _ in range(60):
            status = self.call(all_token,'job_status',jobId=job)
            if status['state']!='running':
                break
            time.sleep(.25)
        assert status['state']=='finished'
        import base64
        chunk = self.call(all_token,'job_download',jobId=job,offset=0)
        assert base64.b64decode(chunk['base64']).startswith(b'SQLite format 3')
        assert chunk['totalBytes']==status['result']['totalBytes']
        self.call(all_token,'job_cancel',jobId=job)
        self.call(all_token,'job_download',True,jobId=job,offset=0)
        print('PASS approved backup, private job and bounded binary transfer')
        self.request(path+'/'+g['connection']['id'],method='DELETE')
        self.request('/mcp',{},t,expected=401)
        assert any(e['operation']=='memory_read' for e in self.request('/api/mcp/audit'))
        print('PASS revocation and audit')


if __name__ == '__main__':
    with tempfile.TemporaryDirectory() as work:
        lab = Lab(work)
        try:
            lab.start()
            lab.run()
        finally:
            lab.stop()
