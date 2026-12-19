#!/usr/bin/env bash
# Inspect the immutable runtime images without starting either binary.
set -euo pipefail
export LC_ALL=C
: "${HUB_IMAGE:?}" "${AGENT_IMAGE:?}" "${EXPECTED:?}"
tmp=$(mktemp -d)
cid=
cleanup() {
    if [[ -n $cid ]]; then docker rm -v "$cid" >/dev/null || true; fi
    rm -rf "$tmp"
}
trap cleanup EXIT

fail() { echo "Artifact verification failed: $*" >&2; exit 1; }

build_id() {
    local path=$1 section=$2 metadata id
    # GNU readelf can warn about the empty interpreter of a split debug ELF.
    metadata=$(readelf -W -h -S -n "$path" 2>"$tmp/readelf.err") || {
        cat "$tmp/readelf.err" >&2
        fail "cannot read $path"
    }
    grep -Eq 'Class:[[:space:]]+ELF64$' <<<"$metadata" &&
        grep -Eq 'Machine:[[:space:]]+Advanced Micro Devices X86-64$' <<<"$metadata" &&
        grep -Eq "[[:space:]][.]$section[[:space:]]+PROGBITS[[:space:]]" <<<"$metadata" ||
        fail "expected x86-64 ELF section .$section in $path"
    id=$(sed -nE 's/^.*NT_GNU_BUILD_ID.*Build ID: ([0-9a-f]+)$/\1/p' <<<"$metadata")
    [[ $id =~ ^[0-9a-f]+$ ]] || fail "missing or ambiguous GNU build ID in $path"
    printf '%s\n' "$id"
}

verify_image() {
    local image=$1 repo=$2 binary=$3 dbg=$4 runtime_id debug_id created
    [[ $image == "$repo@sha256:${image##*:}" && ${image##*:} =~ ^[0-9a-f]{64}$ ]] ||
        fail "expected immutable digest for $repo"
    [[ -s $dbg && -f $dbg && ! -L $dbg ]] || fail "missing symbols for $binary"
    docker pull "$image"
    docker image inspect "$image" | jq -e --arg entry "./$binary" --arg build "CORVUS_BUILD=$EXPECTED" '
        length == 1 and (.[0].Config |
            .WorkingDir == "/app" and .Entrypoint == [$entry] and
            ([.Env[] | select(startswith("CORVUS_BUILD="))] == [$build]))
    ' >/dev/null || fail "wrong entrypoint, working directory or build for $binary"
    created=$(docker create "$image")
    [[ $created =~ ^[0-9a-f]{64}$ ]] || fail "invalid container ID for $binary"
    cid=$created
    docker cp "$cid:/app/$binary" "$tmp/$binary"
    docker rm -v "$cid" >/dev/null
    cid=
    [[ -f $tmp/$binary && ! -L $tmp/$binary && -x $tmp/$binary ]] || fail "missing executable $binary"
    runtime_id=$(build_id "$tmp/$binary" text)
    debug_id=$(build_id "$dbg" debug_info)
    [[ $runtime_id == "$debug_id" ]] || fail "GNU build ID mismatch for $binary"
    printf 'Verified %s %s GNU build ID %s\n' "$image" "$binary" "$runtime_id"
}

verify_image "$HUB_IMAGE" ghcr.io/brhnshn/corvus Corvus.Api debug/Dockerfile/Corvus.Api.dbg
verify_image "$AGENT_IMAGE" ghcr.io/brhnshn/corvus-agent Corvus.Agent debug/Dockerfile.agent/Corvus.Agent.dbg
