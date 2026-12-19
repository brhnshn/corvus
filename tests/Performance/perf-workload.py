"""Run one Hub and one Agent against strictly synthetic, engine-free local data."""
from collections import deque
from contextlib import ExitStack
from http.cookiejar import CookieJar
import json
from math import isfinite
import os
from pathlib import Path
import secrets
import signal
import socket
import subprocess as sp
import sys
from threading import Event, Thread
import time
from urllib.error import HTTPError, URLError
from urllib.request import build_opener, HTTPCookieProcessor, ProxyHandler, Request


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def terminate(proc):
    if proc.poll() is None:
        proc.terminate()
        try:
            proc.wait(8)
        except sp.TimeoutExpired:
            proc.kill()
            proc.wait()


def capture(stream, tail):
    with stream:
        while chunk := stream.read1(4096):
            tail.append(chunk)


def measure(work, hub_bin, agent_bin, dotnet, duration, interval):
    require(os.geteuid() != 0, 'An unprivileged application user is required')
    require({name for _, name in socket.if_nameindex()} == {'lo'}, 'Loopback-only network required')
    require(not any(Path(path).exists() for path in ('/run/docker.sock', '/var/run/docker.sock')),
            'Default Docker sockets must be hidden')
    logs = work / 'logs'
    state = work / 'state'
    logs.mkdir()
    state.mkdir()
    with socket.socket() as sock:
        sock.bind(('127.0.0.1', 0))
        port = str(sock.getsockname()[1])
    address = 'http://127.0.0.1:' + port
    password = secrets.token_urlsafe(24)
    env = dict(PATH='/usr/bin:/bin', HOME=str(work), TMPDIR=str(state), LANG='C.UTF-8',
               DOTNET_PROCESSOR_COUNT='2', DOTNET_CLI_TELEMETRY_OPTOUT='1',
               DOCKER_SOCKET=str(work / 'no-docker.sock'))
    if dotnet:
        env['DOTNET_ROOT'] = str(Path(dotnet).parent)
    cookie_jar = CookieJar()
    client = build_opener(ProxyHandler({}), HTTPCookieProcessor(cookie_jar))
    stopped = Event()
    for sig in (signal.SIGINT, signal.SIGTERM):
        signal.signal(sig, lambda *_: stopped.set())

    def request(path, body=None, method=None):
        payload = None if body is None else json.dumps(body).encode()
        headers = {'Origin': address, 'Content-Type': 'application/json'}
        with client.open(Request(address + path, data=payload, headers=headers, method=method), timeout=3) as response:
            return json.load(response)

    def wait(label, condition):
        for _ in range(90):
            if stopped.is_set() or (work / 'stop').exists():
                raise InterruptedError('Measurement stopped during startup')
            try:
                if condition():
                    return
            except URLError:
                pass
            stopped.wait(.3)
        raise RuntimeError(label + ' did not become ready')

    with ExitStack() as cleanup:
        def launch(label, binary, **options):
            cmd = [binary] if not binary.endswith('.dll') else [dotnet, binary]
            proc = sp.Popen(cmd, cwd=state, env=dict(env, **options), stdin=sp.DEVNULL,
                            stdout=sp.PIPE, stderr=sp.STDOUT)
            tail = deque(maxlen=8)
            thread = Thread(target=capture, args=(proc.stdout, tail), daemon=True)
            thread.start()

            def finish():
                terminate(proc)
                thread.join(2)
                (logs / (label + '.log')).write_bytes(b''.join(tail))

            cleanup.callback(finish)
            return proc

        hub = launch('hub', hub_bin, CORVUS_PORT=port, CORVUS_DATA_DIR=str(state / 'db'),
                     CORVUS_AUTH_ENABLED='true')
        wait('Hub', lambda: hub.poll() is None and request('/api/auth/status')['authEnabled'])
        if request('/api/setup/status')['needsClaim']:
            code = sp.check_output([*hub.args, '--setup-code'], cwd=state, text=True,
                                   env=dict(env, CORVUS_DATA_DIR=str(state/'db'))).strip()
            request('/api/setup/claim',dict(username='perflab',password=password,code=code))
        def login():
            payload = dict(username='perflab', password=password)
            require(request('/api/auth/login', payload)['success'], 'Login failed')

        login()
        setup = request('/api/setup/status')
        if setup['inProgress']:
            for step in (3,4,5):
                setup = request('/api/setup/policy',dict(step=step,revision=setup['revision'],
                                policy=setup['policy']),method='PUT')
            request('/api/setup/complete', dict(revision=setup['revision']))
        agent_system = request('/api/v1/systems/', dict(name='synthetic-performance-agent'))
        system = agent_system['system']['id']
        agent = launch('agent', agent_bin, CORVUS_HUB_URL=address, CORVUS_NODE_KEY=agent_system['nodeKey'])

        def telemetry_health():
            route = '/api/v1/systems/' + system
            try:
                result = request(route)
            except HTTPError as error:
                if error.code not in (401, 403):
                    raise
                cookie_jar.clear()
                login()
                result = request(route)
            point = result.get('latestPoint') or {}
            age = round(time.time() - point.get('timestampUnixSeconds', 0), 2)
            if result['system']['status'] != 'online' or not -5 <= age <= 120:
                return False
            with (logs / 'health.jsonl').open('a') as log:
                log.write(json.dumps(dict(timestamp=int(time.time()), status='online', telemetry_age_seconds=age)) + '\n')
            return True

        wait('Agent telemetry', telemetry_health)
        print('Synthetic Hub and Agent ready; measuring resource use', flush=True)
        monitor = Path(__file__).with_name('monitor.py')
        csv = logs / 'samples.csv'
        collector = sp.Popen([sys.executable, '-B', str(monitor), 'collect', '--seconds', duration,
                               '--interval', interval, '--process', f'hub={hub.pid}',
                               '--process', f'agent={agent.pid}', '--path', str(state), str(csv)],
                              env=dict(env, LAB_DIR=str(work)), start_new_session=True)
        cleanup.callback(terminate, collector)
        next_health = time.monotonic() + 300
        health_error = None
        while collector.poll() is None:
            if stopped.wait(.5) or (work / 'stop').exists():
                terminate(collector)
                break
            require(hub.poll() is None and agent.poll() is None, 'Application exited during measurement')
            if time.monotonic() >= next_health:
                try:
                    require(telemetry_health(), 'Agent is offline or telemetry is stale')
                except (RuntimeError, URLError, ValueError) as error:
                    health_error = error
                    terminate(collector)
                    break
                next_health += 300
        require(collector.returncode == 0, f'Collector exited with {collector.returncode}')
        with (logs / 'summary.json').open('wb') as output:
            sp.run([sys.executable, '-B', str(monitor), 'summarize', str(csv)], check=True, stdout=output)
        print(f'Measurement results: {csv} and {logs / "summary.json"}', flush=True)
        if health_error is not None:
            raise RuntimeError('Health check failed during measurement') from health_error


work, hub, agent, dotnet, duration, interval = sys.argv[1:]
seconds, step = float(duration), float(interval)
require(isfinite(seconds) and 1 <= seconds <= 86400, 'Duration must be between 1 and 86400 seconds')
require(isfinite(step) and 1 <= step <= 600, 'Interval must be between 1 and 600 seconds')
measure(Path(work), hub, agent, dotnet, duration, interval)
