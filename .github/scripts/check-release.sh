#!/usr/bin/env bash
# Refuses a release that must not happen. .github/workflows/release.yml runs it first, on the tag that was pushed, in a
# clone with every branch and tag. It needs GITHUB_REPOSITORY, GITHUB_REF_NAME and GH_TOKEN.
#
# This stops mistakes. It does not stop somebody who can push: the workflow and this script are the ones of the tagged
# commit. Who may create a tag "v*" is a rule of the repository.
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"

tag=$GITHUB_REF_NAME
repo=$GITHUB_REPOSITORY

fail() {
  echo "::error::$*" >&2
  exit 1
}

# A release starts at 1.0.0. 0.x is a build that somebody makes by hand.
[[ $tag =~ ^v[1-9][0-9]{0,4}(\.(0|[1-9][0-9]{0,4})){2}$ ]] ||
  fail "The tag $tag is not a release: it must be v, then three numbers, from v1.0.0 on."

# Only what was a tip of main: a commit that came in with a merge was never tested as it is.
commit=$(git rev-parse HEAD)
tips=$(git rev-list --first-parent origin/main)
grep -qxF "$commit" <<< "$tips" || fail "The commit of $tag is not on the first-parent line of main."
checks=$(gh api "repos/$repo/commits/$commit/check-runs?check_name=ci-ok&filter=latest" \
  --jq '.check_runs[] | select(.app.slug == "github-actions") | .conclusion // .status')
if [ -z "$checks" ] || grep -qvxF success <<< "$checks"; then
  checks=${checks//$'\n'/, }
  fail "ci-ok has not passed on the commit of $tag. It says: ${checks:-nothing}"
fi

# "latest" must never go back.
highest=$(git tag -l 'v*' | grep -xE 'v(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}' | sort -V | tail -n 1)
[ "$highest" = "$tag" ] || fail "There is a higher version tag: $highest."

[ -f install.sh ] || fail "There is no install.sh, which a release attaches."

# A published version is never built a second time.
published=$(gh api --paginate "repos/$repo/releases" --jq '.[] | select(.draft | not) | .tag_name')
! grep -qxF "$tag" <<< "$published" || fail "$tag is published already."

# GitHub creates an environment that a workflow names and that is not there, without any rule. So the approval is
# looked at here, before a job names the environment.
rules=$(gh api "repos/$repo/environments/release" --jq '
  [ ([.protection_rules[]? | select(.type == "required_reviewers") | .reviewers[]?] | length > 0),
    .deployment_branch_policy.custom_branch_policies == true,
    .can_admins_bypass == false ] | map(tostring) | join(" ")') ||
  fail "The environment \"release\" can't be read. Is it set up?"
[ "$rules" = "true true true" ] ||
  fail "The environment \"release\" needs a required reviewer, its own list of tags, and no bypass for admins."
tags=$(gh api "repos/$repo/environments/release/deployment-branch-policies" \
  --jq '.branch_policies[] | "\(.type) \(.name)"')
[ "$tags" = "tag v*" ] || fail "The environment \"release\" must allow the tags v* and nothing else."

echo "$tag can be released."
