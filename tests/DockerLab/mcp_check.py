"""MCP checks for the isolated two-engine lab in tunnel.py."""
import datetime as dt
import json
from urllib.request import Request, build_opener, ProxyHandler


def exercise(api, url, nodes, ids, wait, check, verify):
    permissions = [
        dict(operation=op, systemId=nodes[0], resourceId=ids[0] if op.startswith('container_') else '', approval=False)
        for op in ('memory_read', 'container_stats', 'container_stop', 'container_start', 'container_terminal_open')]
    grant = dict(name='lab-mcp', permissions=permissions, hub=False, systemIds=[nodes[0]], fullAccess=False,
                 includeFutureOperations=False, includeFutureSystems=False,
                 expiresAt=(dt.datetime.now(dt.timezone.utc)+dt.timedelta(hours=1)).isoformat())
    path = '/api/mcp/connections'
    created = api(path, grant)
    token = created['token']
    other = api(path, grant)['token']
    client = build_opener(ProxyHandler({}))

    def call(name, expected=True, key=token, **args):
        body = dict(jsonrpc='2.0', id=1, method='tools/call', params=dict(name=name, arguments=args))
        headers = {'Content-Type': 'application/json', 'Authorization': 'Bearer '+key}
        with client.open(Request(url+'/mcp', json.dumps(body).encode(), headers), timeout=25) as r:
            msg = json.load(r)['result']
        result = json.loads(msg['content'][0]['text'])
        check(msg['isError'] != expected, name+' unexpected result '+str(result.get('error',''))[:50])
        return result

    target = dict(systemId=nodes[0], id=ids[0])
    sample = call('memory_read', systemId=nodes[0])
    check(sample['ramTotalMb'] > 0 and 'cpuPercent' not in sample and not sample['agentOffline'], 'RAM projection')
    call('memory_read', False, systemId=nodes[1])
    call('container_stop', False, systemId=nodes[1], id=ids[1])
    call('container_stop', False, systemId=nodes[0], id=ids[1])
    verify('running','running')
    check(call('container_stats', **target)['containerId']==ids[0], 'Scoped stats')
    call('container_stop', **target)
    verify('exited','running')
    call('container_start', **target)
    verify('running','running')
    print('PASS MCP scoped reads, mutations and disjoint targets', flush=True)
    terminal = call('container_terminal_open', shell='/bin/sh', **target)['jobId']
    call('terminal_read', False, key=other, jobId=terminal)

    def opened():
        state = call('terminal_read', jobId=terminal)
        check(state['state'] != 'Closed', 'Terminal closed '+str(state.get('failure')))
        return state['state']=='Open'
    wait('MCP terminal attached', opened)
    call('terminal_write', jobId=terminal, text='cat /version\n')
    output = []

    def received():
        output.append(call('terminal_read', jobId=terminal)['text'])
        return 'latest' in ''.join(output)
    wait('MCP terminal returned fixture version', received)
    call('terminal_close', jobId=terminal)
    wait('MCP terminal closed', lambda: call('terminal_read', jobId=terminal)['state']=='Closed')
    print('PASS MCP terminal ownership and close', flush=True)
