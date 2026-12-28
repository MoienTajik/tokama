#!/usr/bin/env bash
# Fails unless every job that "ci-ok" needs has passed. Only "sign-off" may be skipped, and only when the run is not
# for a pull request: it has no commits to check then.
#
# NEEDS is the workflow's `toJSON(needs)`, EVENT its event name.
set -euo pipefail
: "${NEEDS:?}" "${EVENT:?}"

count=$(jq 'length' <<< "$NEEDS")
[ "$count" -gt 0 ] || { echo "::error::No results to check"; exit 1; }
bad=$(jq -r --arg event "$EVENT" 'to_entries[]
  | select(.value.result != "success"
      and (.key != "sign-off" or .value.result != "skipped" or $event == "pull_request"))
  | "\(.key): \(.value.result)"' <<< "$NEEDS")
if [ -n "$bad" ]; then
  echo "::error::Jobs that did not pass"
  printf '%s\n' "$bad"
  exit 1
fi
echo "All $count jobs passed."
