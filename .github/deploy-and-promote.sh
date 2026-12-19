#!/usr/bin/env bash
set -euo pipefail

require_main() {
    local head
    head=$(git ls-remote --exit-code origin refs/heads/main | cut -f1)
    if [[ "$head" != "$GITHUB_SHA" ]]; then
        echo 'A different revision is on main. Skipping latest promotion.'
        exit 1
    fi
}

latest_digest() {
    local digest
    digest=$(docker buildx imagetools inspect "$1:latest" | awk '/^Digest:/ {print $2}') || return 1
    [[ "$digest" =~ ^sha256:[0-9a-f]{64}$ ]] || return 1
    printf '%s' "$digest"
}

tag_latest() {
    docker buildx imagetools create --prefer-index=false -t "${1%@*}:latest" "$1"
}

require_main
[[ "$HUB_IMAGE" =~ ^ghcr\.io/brhnshn/corvus@sha256:[0-9a-f]{64}$ ]]
[[ "$AGENT_IMAGE" =~ ^ghcr\.io/brhnshn/corvus-agent@sha256:[0-9a-f]{64}$ ]]
hub=${HUB_IMAGE%@*}
agent=${AGENT_IMAGE%@*}
old_agent=$(latest_digest "$agent")
old_hub=$(latest_digest "$hub")
report() {
    printf '%s\n' "$1"
    if [[ -n "${GITHUB_STEP_SUMMARY:-}" ]]; then
        printf '%s\n\n' "$1" >> "$GITHUB_STEP_SUMMARY" || echo '::warning::Cannot write step summary'
    fi
}
report "Previous Hub: $hub@$old_hub"
report "Previous agent: $agent@$old_agent"
# Registry writes are separate. On a partial failure, only revert our own tags.
restore_tag() {
    local current
    current=$(latest_digest "${1%@*}") || { echo "Cannot inspect $1 for recovery"; return 1; }
    if [[ "$current" == "${1#*@}" ]]; then
        tag_latest "${1%@*}@$2" || return 1
        current=$(latest_digest "${1%@*}") || return 1
        [[ "$current" == "$2" ]]
    fi
}
recover() {
    if [[ "$deploy_started" == false ]]; then
        restore_tag "$HUB_IMAGE" "$old_hub" || report '::error::Check Hub latest manually'
        return
    fi
    report '::warning::Deployment may have migrated SQLite. Hub latest left untouched. No automatic database downgrade.'
    report 'Before retrying, check the deployment status, running Hub digest, /api/ready build and SQLite schema. Verify the backup before any manual rollback. Never start the previous Hub against a migrated database.'
    if [[ "$agent_attempted" == true ]]; then
        restore_tag "$AGENT_IMAGE" "$old_agent" || report '::error::Check agent latest manually'
    fi
}

# The deployment service runs Compose against the fixed Hub latest tag.
# Keep the agent on its previous release until the live build is confirmed.
agent_attempted=false
deploy_started=false
trap recover EXIT
trap 'exit 1' INT TERM
tag_latest "$HUB_IMAGE"
[[ "$(latest_digest "$hub")" == "${HUB_IMAGE#*@}" ]]
# Once handed off, even a timeout can mean the migration has already run.
deploy_started=true
bash .github/verify-deploy.sh
head=$(git ls-remote --exit-code origin refs/heads/main | cut -f1)
[[ "$head" == "$GITHUB_SHA" ]]
[[ "$(latest_digest "$hub")" == "${HUB_IMAGE#*@}" && "$(latest_digest "$agent")" == "$old_agent" ]]
agent_attempted=true
tag_latest "$AGENT_IMAGE"
[[ "$(latest_digest "$agent")" == "${AGENT_IMAGE#*@}" ]]
trap - EXIT INT TERM
