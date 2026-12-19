#!/usr/bin/env bash
# Retry only the observation. A second POST can start a second replacement.
set -euo pipefail
: "${DEPLOY_URL:?}" "${DEPLOY_TOKEN:?}" "${DEPLOY_PAYLOAD:?}" "${CORVUS_READY_URL:?}" "${CORVUS_READY_TOKEN:?}" "${EXPECTED_BUILD:?}"
response=$(mktemp)
trap 'rm -f "$response"' EXIT
code=$(curl -q -s -o "$response" -w '%{http_code}' --connect-timeout 15 --max-time 90 \
    -H "Authorization: Bearer $DEPLOY_TOKEN" -H 'Content-Type: application/json' \
    --data-binary "$DEPLOY_PAYLOAD" "$DEPLOY_URL")
[[ "$code" =~ ^2[0-9][0-9]$ ]] || { echo "Deploy request failed ($code)"; exit 1; }
if jq -e 'type == "object" and (.success == false or .Success == false)' "$response" >/dev/null 2>&1; then
    echo 'Deployment rejected'
    exit 1
fi
for _ in {1..30}; do
    code=$(curl -q -s -o "$response" -w '%{http_code}' --connect-timeout 5 --max-time 10 \
       -H "Authorization: Bearer $CORVUS_READY_TOKEN" -H 'Cache-Control: no-cache'  "$CORVUS_READY_URL") || code=000
    if [[ "$code" == 200 && "$(cat "$response")" == "$EXPECTED_BUILD" ]]; then
        echo "Running build verified: $EXPECTED_BUILD"
        exit 0
    fi
    sleep 5
done
echo 'Running Hub did not confirm the expected build and readiness'
exit 1
