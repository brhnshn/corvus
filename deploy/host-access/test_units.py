"""Exercise the gate without sending any real service command."""
import io
import runpy
import sys
from pathlib import Path
from unittest.mock import patch

def check(argv, allowed):
    payload = ('\0'.join(argv) + '\0').encode()
    with patch('sys.stdin', io.TextIOWrapper(io.BytesIO(payload))), patch('signal.alarm', create=True), \
         patch('os.chdir'), patch('os.execve', side_effect=SystemExit(0)) as execute:
        try:
            runpy.run_path(str(Path(__file__).with_name('units.py')))
        except SystemExit as e:
            assert e.code == (0 if allowed else 64), argv
        else:
            raise AssertionError(argv)
        assert execute.called == allowed
        if allowed:
            command, args, env = execute.call_args.args
            assert command == '/usr/bin/' + argv[0] and args[0] == argv[0]
            assert env['SYSTEMD_PAGER'] == 'cat'

if __name__ == '__main__':
    for action in ['start','stop','restart','enable','disable']:
        check(['systemctl',action,'--','example.service'], True)
    check(['systemctl','list-units','--type=service','--output=json','--no-pager'], True)
    check(['systemctl','--no-ask-password','--no-pager','start','--','example.timer'], True)
    check(['journalctl','-u','example.service','-n','10','--no-pager'], True)
    for unit in ['../x.service','x.service\n','--help.service','example.timer','x.service --all']:
        check(['systemctl','start','--',unit], False)
    check(['systemctl','daemon-reload'], False)
    check(['journalctl','-u','example.service','-n','1001','--no-pager'], False)
    check(['journalctl','--no-pager','--quiet','--output=json','--output-fields=MESSAGE',
           '--unit=example.service','--cursor=s=abcd;i=1'], True)
    print('16 gate checks passed')
