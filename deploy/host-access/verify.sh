#!/bin/sh
set -eu
d=/etc/corvus-ssh/local-host
test "$CORVUS_SYSTEMD_ENABLED" = true
test -d "$CORVUS_FILE_ROOT" && test -w "$CORVUS_FILE_ROOT"
test "$(stat -c %a "$CORVUS_FILE_ROOT")" = 700
test -s "$d/units"
host=$(sed -n 's/.*"host":"\([0-9.]*\)".*/\1/p' "$d/target.json")
port=$(sed -n 's/.*"port":\([0-9]*\).*/\1/p' "$d/target.json")
account=$(ssh -nT -F /dev/null -oConnectTimeout=5 -oBatchMode=yes -oIdentitiesOnly=yes -oStrictHostKeyChecking=yes -oHostKeyAlias=corvus-local-host -oUserKnownHostsFile="$d/known_hosts" -i "$d/key" -p "$port" "corvus-ops@$host" id -un)
test "$account" = corvus-ops
systemctl list-units --type=service --output=json --no-pager >/dev/null
journalctl --quiet --no-pager -n 1 --output=json --output-fields=_BOOT_ID >/dev/null
echo "Host profile, systemd, journal and private directory verified."
