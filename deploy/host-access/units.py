#!/usr/bin/python3 -I
import os, re, sys, signal
signal.alarm(4)
raw=sys.stdin.buffer.read(4097)
if not raw.endswith(b'\0') or len(raw)>4096: sys.exit(64)
args=raw[:-1].decode('ascii').split('\0')
service=r'[A-Za-z0-9_][A-Za-z0-9_@.-]{0,246}\.service'
cursor=r'[A-Za-z0-9_]+=[A-Za-z0-9_-]+(?:;[A-Za-z0-9_]+=[A-Za-z0-9_-]+)*'
def execute(tool):
    signal.alarm(10)
    os.chdir('/')
    os.execve('/usr/bin/'+tool,[tool,*args[1:]],dict(PATH='/usr/bin:/bin',LANG='C.UTF-8',SYSTEMD_PAGER='cat',SYSTEMD_COLORS='0',SYSTEMD_ASK_PASSWORD='0'))
def count(n):
    return n.isdigit() and 1<=int(n)<=1000
match args:
    case ['systemctl','list-units','--type=service','--output=json'] | ['systemctl','list-units','--type=service','--output=json','--no-pager'] | ['systemctl','list-units','--all','--type=timer','--output=json','--no-pager']:
        execute('systemctl')
    case ['systemctl', ('start'|'stop'|'restart'|'enable'|'disable'), '--', unit] if re.fullmatch(service,unit):
        args.insert(1,'--no-ask-password')
        execute('systemctl')
    case ['systemctl','--no-ask-password','--no-pager', ('start'|'stop'), '--', unit] if re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9_@.-]{0,193}\.timer',unit):
        execute('systemctl')
    case ['journalctl','--quiet','--no-pager','-n','1','--output=json','--output-fields=_BOOT_ID']:
        execute('journalctl')
    case ['journalctl','-u',unit,'-n',n,'--no-pager'] if re.fullmatch(service,unit) and count(n):
        execute('journalctl')
    case ['journalctl','--no-pager','--quiet','--output=json','--output-fields=MESSAGE',u,limit] if re.fullmatch('--unit='+service,u):
        if (limit.startswith('--lines=') and count(limit[8:])) or (len(limit)<=1033 and re.fullmatch('--cursor='+cursor,limit)):
            execute('journalctl')
sys.exit(64)
