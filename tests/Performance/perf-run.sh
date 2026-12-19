#!/bin/bash
set -euo pipefail
toolkit=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
if [[ ${1:-} == --isolated ]]; then
    shift
    [[ $EUID == 0 && $$ == 1 ]]
    uid=$1; gid=$2; shift 2
    mount -t tmpfs -o mode=755 tmpfs /run
    for dir in /var/lib/docker /var/lib/containerd; do
        if [[ -d $dir ]]; then mount -t tmpfs -o mode=700 tmpfs "$dir"; fi
    done
    ip link set lo up
    exec setpriv --reuid="$uid" --regid="$gid" --clear-groups --no-new-privs --reset-env \
        /usr/bin/python3 -B "$toolkit/perf-workload.py" "$@"
fi
if [[ $EUID == 0 || $# -lt 3 || $# -gt 5 ]]; then
    echo "Usage: $0 OUTPUT_DIRECTORY HUB AGENT [DURATION_SECONDS] [INTERVAL_SECONDS]" >&2
    exit 2
fi
output=$(realpath -- "$1")
hub=$(realpath -e -- "$2")
agent=$(realpath -e -- "$3")
case "$hub:$agent" in
    *.dll:*|*:*.dll) dotnet=$(realpath -e -- "$(command -v dotnet)") ;;
    *) dotnet="" ;;
esac
mkdir -p -- "$output"
umask 077
work=$(mktemp -d -- "$output/perf.XXXXXXXX")
echo "Measurement directory: $work"
trap 'touch -- "$work/stop"' INT TERM
sudo -n /usr/bin/unshare --propagation private --mount --net --pid --ipc --fork --kill-child=SIGTERM --mount-proc \
    "$toolkit/perf-run.sh" --isolated "$(id -u)" "$(id -g)" \
    "$work" "$hub" "$agent" "$dotnet" "${4:-86400}" "${5:-60}" &
worker=$!
set +e
wait "$worker"
status=$?
if [[ -e "$work/stop" ]] && kill -0 "$worker" 2>/dev/null; then
    wait "$worker"
    status=$?
fi
exit "$status"
