#!/bin/bash
set -euo pipefail
umask 077
export PATH=/usr/sbin:/usr/bin:/sbin:/bin
base=/etc/corvus-host
home=/var/lib/corvus-ops
unit_home=/var/lib/corvus-units
net=corvus-host
bridge=br-corvus-host
rule=/etc/sudoers.d/corvus-units
helper=/usr/local/sbin/corvus-units
files=/srv/corvus-files
here=$(dirname "$(readlink -f "$0")")
case "${1:-}" in
  enable|disable) ;;
  *) echo "Host access is opt-in. Usage: sudo bash $0 enable|disable [--apply]";exit 2;;
esac
[[ $EUID == 0 && -d /run/systemd/system && ! -e /.dockerenv ]] || { echo "Run on a systemd Linux host as root";exit 1; }
apply=no
if [[ $# == 2 && $2 == --apply ]];then
  apply=yes
  test -f docker-compose.yml
  docker compose -f docker-compose.yml config -q
  identity="$(pwd -P)|$(docker compose -f docker-compose.yml config --format json | python3 -I -c 'import json,sys;d=json.load(sys.stdin);print(d["name"],d["volumes"]["corvus-data"]["name"])')"
  if [[ $1 == disable ]];then
    [[ -f "$base/project" && $(cat "$base/project") == "$identity" ]] || { echo "Compose project or data volume mismatch";exit 1; }
  fi
elif [[ $# != 1 ]];then exit 2;fi
exec 9>/run/corvus-host.lock
flock -n 9
firewall() {
  ufw "$@" allow in on "$bridge" from "$client" to "$gateway" port "$port" proto tcp
}
if [[ $1 == disable ]]; then
  test -f "$base/installed"
  if [[ $apply == yes ]];then docker compose -f docker-compose.yml up -d --no-deps --force-recreate corvus;fi
  read -r client gateway port ufw_enabled < "$base/installed"
  connections=$(docker network inspect "$net" -f '{{len .Containers}}')
  test "$connections" = 0 || { echo "Remove the host overlay from the running container first";exit 1; }
  for account in corvus-ops corvus-units;do
    if id "$account" &>/dev/null;then
      test "$(getent passwd "$account" | cut -d: -f6)" = "/var/lib/$account"
    fi
  done
  rm -f "$rule" "$home/.ssh/authorized_keys" "$unit_home/.ssh/authorized_keys"
  rm -f "$helper" "$base"/ssh/local-host/{key,key.pub,units,units.pub}
  for account in corvus-ops corvus-units;do
    if id "$account" &>/dev/null;then userdel "$account";fi
    for dir in "/var/lib/$account/.ssh" "/var/lib/$account";do
      if [[ -d $dir ]];then rmdir "$dir";fi
    done
  done
  if [[ $ufw_enabled == yes && ! -e $base/firewall-removed ]];then firewall delete;touch "$base/firewall-removed";fi
  docker network rm "$net"
  mv "$base" "$base.disabled-$(date +%s)"
  echo "Disabled. Managed files retained."
  exit
fi
for cmd in docker sshd ssh-keygen visudo python3 journalctl sudo useradd systemctl; do command -v "$cmd" >/dev/null;done
python3 -I -c 'import sys;assert sys.version_info >= (3,10)'
test -f /etc/ssh/ssh_host_ed25519_key.pub
port=$(sshd -T | awk '$1=="port" && !found {print $2;found=1}')
[[ $port =~ ^[0-9]+$ ]]
if id corvus-ops &>/dev/null || id corvus-units &>/dev/null || docker network inspect "$net" &>/dev/null;then echo "Account or network already exists";exit 1;fi
for path in "$base" "$home" "$unit_home" "$rule" "$rule.new" "$helper";do
  if [[ -e $path || -L $path ]];then echo "Refusing to replace $path";exit 1;fi
done
if [[ -e $files || -L $files ]];then
  [[ -d $files && ! -L $files && $(stat -c %u:%g:%a "$files") == 0:0:700 && -f /etc/corvus-files.managed ]] || { echo "Refusing existing file root";exit 1; }
else
  install -d -m700 "$files"
  touch /etc/corvus-files.managed
fi
install -d -m700 "$base" "$base/ssh" "$base/ssh/local-host"
ufw_enabled=no
created_net=no
created_user=no
created_units=no
source "$here/accounts.sh"
rollback() {
  set +e
  rm -f "$rule" "$helper" "$home/.ssh/authorized_keys"
  if [[ $ufw_enabled == yes ]];then firewall delete;fi
  if [[ $created_net == yes ]];then docker network rm "$net";fi
  if [[ $created_units == yes ]];then rm -f "$unit_home/.ssh/authorized_keys";userdel corvus-units;rmdir "$unit_home/.ssh" "$unit_home";fi
  if [[ $created_user == yes ]];then userdel corvus-ops; rmdir "$home/.ssh" "$home";fi
  rm -f "$base/ssh/local-host/key" "$base/ssh/local-host/units" "$rule.new"
  mv "$base" "$base.failed-$(date +%s)"
}
trap rollback EXIT
docker network create --internal --opt com.docker.network.bridge.name="$bridge" "$net"
created_net=yes
gateway=$(docker network inspect "$net" -f '{{(index .IPAM.Config 0).Gateway}}')
client=$(python3 -I -c 'import ipaddress,sys;print(ipaddress.IPv4Address(sys.argv[1])+1)' "$gateway")
useradd --system --no-create-home --home-dir "$home" --shell /bin/bash --user-group corvus-ops
created_user=yes
install -d -m755 "$home" "$home/.ssh"
p="$base/ssh/local-host"
ssh-keygen -q -t ed25519 -N '' -f "$p/key" -C corvus-local-host
printf 'from="%s",restrict,pty %s\n' "$client" "$(cat "$p/key.pub")" > "$home/.ssh/authorized_keys"
chmod 644 "$home/.ssh/authorized_keys"
awk '{print "corvus-local-host",$1,$2}' /etc/ssh/ssh_host_ed25519_key.pub > "$p/known_hosts"
printf '{"host":"%s","port":%s,"user":"corvus-ops"}\n' "$gateway" "$port" > "$p/target.json"
install -m755 "$here/units.py" "$helper"
create_units_account
sed "s/@PORT@/$port/g;s/@GATEWAY@/$gateway/g" "$here/bridge.sh" > "$base/bridge"
chmod 755 "$base/bridge"
if command -v ufw >/dev/null && LC_ALL=C ufw status | grep '^Status: active' >/dev/null;then
  firewall
  ufw_enabled=yes
fi
sed "s/@CLIENT@/$client/g" "$here/compose.template" > "$base/compose.yaml"
printf '%s %s %s %s\n' "$client" "$gateway" "$port" "$ufw_enabled" > "$base/installed"
if [[ $apply == yes ]];then printf '%s\n' "$identity" > "$base/project";fi
trap - EXIT
if [[ $apply == yes ]];then
  docker compose -f docker-compose.yml -f "$base/compose.yaml" up -d --no-deps --wait corvus
  docker compose -f docker-compose.yml -f "$base/compose.yaml" exec -T corvus sh -se < "$here/verify.sh"
else
  echo "Prepared. Apply with docker compose -f docker-compose.yml -f /etc/corvus-host/compose.yaml up -d corvus"
fi
