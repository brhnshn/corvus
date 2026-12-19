#!/bin/sh
set -eu
d=/etc/corvus-ssh/local-host
printf '%s\0' "${0##*/}" "$@" | /usr/bin/ssh -F /dev/null -T -oBatchMode=yes -oConnectTimeout=3 -oClearAllForwardings=yes -oIdentitiesOnly=yes -oIdentityAgent=none -oStrictHostKeyChecking=yes -oGlobalKnownHostsFile=/dev/null -oHostKeyAlias=corvus-local-host -oUserKnownHostsFile=$d/known_hosts -i "$d/units" -p @PORT@ corvus-units@@GATEWAY@
