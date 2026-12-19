"""Sample application process CPU and RSS and allocated bytes in lab paths."""
import argparse
import csv
import json
from math import isfinite
import os
from pathlib import Path
import signal
import socket
import subprocess
from threading import Event
import time

FIELDS = 'utc elapsed_seconds process pid rss_bytes cpu_seconds cpu_percent disk_bytes'.split()


def process_sample(pid):
    fields = Path(f'/proc/{pid}/stat').read_text().rsplit(')', 1)[1].split()
    cpu = (int(fields[11]) + int(fields[12])) / os.sysconf('SC_CLK_TCK')
    return fields[19], int(fields[21]) * os.sysconf('SC_PAGE_SIZE'), cpu


def collect(args):
    if os.geteuid() == 0 or Path('/run/docker.sock').exists():
        raise RuntimeError('Run in the isolated namespace as the unprivileged lab user')
    if {name for _, name in socket.if_nameindex()} != {'lo'}:
        raise RuntimeError('Loopback-only namespace required')
    lab = Path(os.environ['LAB_DIR']).resolve()
    paths = [Path(path).resolve(strict=True) for path in args.path]
    output = args.csv.resolve()
    if output.parent != lab / 'logs' or any(lab not in path.parents for path in paths):
        raise RuntimeError('Output must be in lab logs and disk paths must be inside the lab')
    processes = {name: int(pid) for name, pid in (item.split('=', 1) for item in args.process)}
    identities = {name: process_sample(pid)[0] for name, pid in processes.items()}
    stopped = Event()
    signal.signal(signal.SIGTERM, lambda *_: stopped.set())
    signal.signal(signal.SIGINT, lambda *_: stopped.set())
    started = time.monotonic()
    previous = {}
    with output.open('x', newline='') as stream:
        writer = csv.DictWriter(stream, FIELDS)
        writer.writeheader()
        while not stopped.is_set():
            elapsed = time.monotonic() - started
            utc = time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime())
            disk_rows = subprocess.check_output(
                ['du', '-s', '-B1', '--', *map(str, paths)], text=True, timeout=30
            )
            disk = sum(int(line.split()[0]) for line in disk_rows.splitlines())
            for name, pid in processes.items():
                identity, rss, cpu = process_sample(pid)
                if identity != identities[name]:
                    raise RuntimeError(f'{name} PID was reused')
                percent = ''
                if name in previous:
                    before, cpu_before = previous[name]
                    percent = round(100 * (cpu - cpu_before) / (elapsed - before), 3)
                previous[name] = (elapsed, cpu)
                writer.writerow(dict(utc=utc, elapsed_seconds=round(elapsed, 3), process=name,
                                     pid=pid, rss_bytes=rss, cpu_seconds=cpu,
                                     cpu_percent=percent, disk_bytes=disk))
            stream.flush()
            if elapsed >= args.seconds:
                break
            stopped.wait(min(args.interval, args.seconds - elapsed))


def summarize(path):
    samples = {}
    disk_first = disk_last = None
    with path.open(newline='') as stream:
        for row in csv.DictReader(stream):
            name = row['process']
            sample = samples.setdefault(name, dict(samples=0, peak_rss_bytes=0, peak_cpu_percent=0))
            sample['samples'] += 1
            sample['peak_rss_bytes'] = max(sample['peak_rss_bytes'], int(row['rss_bytes']))
            sample['peak_cpu_percent'] = max(sample['peak_cpu_percent'], float(row['cpu_percent'] or 0))
            elapsed = float(row['elapsed_seconds'])
            cpu = float(row['cpu_seconds'])
            if sample['samples'] == 1:
                sample['initial_cpu_seconds'] = cpu
                sample['start_seconds'] = elapsed
            sample['cpu_seconds'] = round(cpu - sample['initial_cpu_seconds'], 3)
            sample['duration_seconds'] = round(elapsed - sample['start_seconds'], 3)
            disk_last = int(row['disk_bytes'])
            if disk_first is None:
                disk_first = disk_last
    for sample in samples.values():
        del sample['initial_cpu_seconds'], sample['start_seconds']
    print(json.dumps(dict(processes=samples, initial_disk_bytes=disk_first, final_disk_bytes=disk_last), indent=2))


parser = argparse.ArgumentParser(description=__doc__)
commands = parser.add_subparsers(dest='command', required=True)
sampling = commands.add_parser('collect')
sampling.add_argument('--seconds', type=float, default=86400)
sampling.add_argument('--interval', type=float, default=60)
sampling.add_argument('--process', action='append', required=True, metavar='LABEL=PID')
sampling.add_argument('--path', action='append', required=True)
sampling.add_argument('csv', type=Path)
summary = commands.add_parser('summarize')
summary.add_argument('csv', type=Path)
args = parser.parse_args()
if args.command == 'collect':
    if not isfinite(args.seconds) or not 1 <= args.seconds <= 86400:
        parser.error('seconds must be between 1 and 86400')
    if not isfinite(args.interval) or not 1 <= args.interval <= 600:
        parser.error('interval must be between 1 and 600')
    collect(args)
else:
    summarize(args.csv)
