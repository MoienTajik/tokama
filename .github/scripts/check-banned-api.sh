#!/usr/bin/env bash
# Fails unless the banned-API rule (RS0030) stops a real build of every project under src/.
#
# check-build-files.sh and SourceLayoutTests look for the known ways to switch the rule off. This check does not look
# for a way. It puts a file that calls DateTime.Now into each project, builds the project, and expects the build to
# fail with RS0030 in that file. So it also fails when the analyzer is off for a reason nobody has found yet. CI runs
# it directly after the build, before any test code runs (.github/workflows/ci.yml, step "Check the banned-API rule").
#
# It needs a finished Release build (`dotnet build -c Release`). Then run
#   bash .github/scripts/check-banned-api.sh
set -uo pipefail
cd "$(git rev-parse --show-toplevel)" || exit 1

projects=$(git ls-files -- 'src/*.csproj') || exit 1
[ -n "$projects" ] || { echo "::error::No project file under src/"; exit 1; }

canary=""
trap '[ -z "$canary" ] || rm -f "$canary"' EXIT

failed=0
while IFS= read -r project; do
  canary="$(dirname "$project")/BannedApiCanary.cs"
  [ ! -e "$canary" ] || { echo "::error::$canary exists already"; canary=""; exit 1; }
  printf '%s\n' 'internal static class BannedApiCanary' '{' \
    '    internal static System.DateTime Now() => System.DateTime.Now;' '}' > "$canary"
  # The projects it refers to are built already; only this project is compiled.
  log=$(dotnet build "$project" --no-restore -c Release -p:BuildProjectReferences=false 2>&1)
  status=$?
  rm -f "$canary"
  canary=""
  if [ "$status" -ne 0 ] && printf '%s\n' "$log" | grep -q 'BannedApiCanary\.cs([0-9,]*): error RS0030'; then
    echo "$project: RS0030 stops the build."
  else
    echo "::error::$project: a call to DateTime.Now did not fail the build with RS0030 (exit code $status)"
    printf '%s\n' "$log" | tail -n 15
    failed=1
  fi
done <<< "$projects"

[ "$failed" -eq 0 ] || exit 1
echo "Banned-API rule: ok."
