#!/bin/bash
set -euo pipefail
: "${CORVUS_LAB_SOCKET:?}" "${CORVUS_LAB_SOCKET_B:?}" "${CORVUS_LAB_ROOT:?}" "${CORVUS_LAB_ROOT_B:?}"
[[ $EUID != 0 && ! -S /run/docker.sock && ! -S /var/run/docker.sock ]]
[[ "$CORVUS_LAB_ROOT" != "$CORVUS_LAB_ROOT_B" && "$CORVUS_LAB_SOCKET" != "$CORVUS_LAB_SOCKET_B" ]]
python3 -B -c 'import socket,sys; sys.exit(any(n!="lo" for _,n in socket.if_nameindex()))'
unset DOCKER_CONTEXT DOCKER_HOST
sockets=("$CORVUS_LAB_SOCKET" "$CORVUS_LAB_SOCKET_B")
roots=("$CORVUS_LAB_ROOT" "$CORVUS_LAB_ROOT_B")
for i in 0 1; do
    [[ -S "${sockets[i]}" && "${roots[i]}" = /* && "${roots[i]}" != / && "${roots[i]}" != /var/lib/docker ]]
    [[ "$(docker --host "unix://${sockets[i]}" info --format '{{.DockerRootDir}}')" = "${roots[i]}" ]]
done
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
cd "$tmp"
mkdir -p fs/{bin,tmp,etc,data}
chmod 1777 fs/tmp
cp /usr/bin/busybox fs/bin/
for x in sh sleep true false echo touch cat ls grep test mkdir rm date id dd head tail wc sync httpd wget stat; do
    ln -s busybox "fs/bin/$x"
done
for i in 0 1; do
    export DOCKER_HOST="unix://${sockets[i]}"
    for v in old latest; do
        echo "$v" >fs/version
        tar cf - -C fs . | docker import --change 'CMD ["/bin/sleep","3600"]' - "localhost:5000/lab/app:$v"
        if [[ $i = 0 ]]; then docker push "localhost:5000/lab/app:$v"; fi
    done
    docker run --rm --network none localhost:5000/lab/app:latest /bin/sh -c 'cat /version'
done
