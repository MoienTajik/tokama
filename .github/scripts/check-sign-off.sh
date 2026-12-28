#!/usr/bin/env bash
# Fails unless every commit of a pull request has a Signed-off-by line with its author's address
# (Developer Certificate of Origin, see CONTRIBUTING.md). `git commit -s` adds it.
#
#   bash .github/scripts/check-sign-off.sh <base> <head>
#
# Merge commits are left out. So are Dependabot's commits in a pull request that Dependabot opened (PR_AUTHOR). The
# commit's author alone proves nothing: anybody can set it.
set -euo pipefail
base=${1:?the base commit}
head=${2:?the head commit}
dependabot='49699333+dependabot[bot]@users.noreply.github.com'

all=$(git rev-list "$base..$head" --)
[ -n "$all" ] || { echo "::error::No commits between $base and $head"; exit 1; }
commits=$(git rev-list --no-merges "$base..$head" --)

failed=0
for commit in $commits; do
  author=$(git log -1 --format=%ae "$commit" --)
  if [ "${PR_AUTHOR:-}" = 'dependabot[bot]' ] && [ "$author" = "$dependabot" ]; then
    continue
  fi
  signed=$(git log -1 --format='%(trailers:key=Signed-off-by,valueonly)' "$commit" --)
  if [ -z "$author" ] || ! grep -qiF -e "<$author>" <<< "$signed"; then
    echo "::error::Commit $commit has no Signed-off-by line with its author's address (git commit --amend -s)"
    failed=1
  fi
done

[ "$failed" -eq 0 ] || exit 1
echo "Sign-off: ok."
