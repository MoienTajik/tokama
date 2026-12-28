#!/usr/bin/env bash
# Fails unless every guard test ran and passed.
#
# A guard test that something drops from the run (a test filter in a file the tools read by themselves, a file taken
# out of the build, a Skip) cannot report that: CI would stay green with its rule open. So this reads the guard tests'
# names from their source files and looks each one up in the results. More: docs/ARCHITECTURE.md.
#
#   bash .github/scripts/check-guard-tests.sh <results folder> <number of result files>
#
# CI runs the tests in shares, one result file each. The number must fit, and no test may be in two files. After one
# local `dotnet test` the number is 1.
#
# It reads tests in the form that `dotnet format` leaves: [global::Xunit.Fact] or [global::Xunit.Theory] on its own line,
# then a public method.
# A file with a test in another form fails here, with its name.
#
# A guard file writes each assertion as global::Xunit.Assert, and each test attribute in full too, as
# [global::Xunit.Fact]. A bare "Assert" or "Fact" is looked up by name, and a new file elsewhere can give that name a
# class of its own: the guard tests then pass and check nothing. A "using" alias does not help, because the same trick
# works on the names it is made of.
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"

guards=(
  'tests/Tokama.Tests/Architecture/**/*.cs'
  tests/Tokama.Tests/Shared/Auth/AnonymousEndpointTests.cs
  tests/Tokama.Tests/Shared/Auth/ProfileIdGuardTests.cs
)

folder=${1:?the results folder}
wanted=${2:?the number of result files}
shopt -s nullglob
results=("$folder"/*.trx)
shopt -u nullglob
[ "${#results[@]}" -eq "$wanted" ] && [ "$wanted" -gt 0 ] ||
  { echo "::error::Expected $wanted .trx files in $folder, found ${#results[@]}"; exit 1; }

# What is left of a short name once the full ones are gone: "Assert", or an attribute such as [Fact] or [.., Theory].
short='(^|[^A-Za-z0-9_])Assert([^A-Za-z0-9_]|$)'
short+='|(\[|,)[[:space:]]*([a-z]+:[[:space:]]*)?([A-Za-z0-9_]+(\.|::))*(Fact|Theory|InlineData|MemberData|ClassData)(Attribute)?([]\(,[:space:]]|$)'
expected=""
bare=""
for guard in "${guards[@]}"; do
  files=$(git ls-files -- ":(glob)$guard")
  [ -n "$files" ] || { echo "::error::No guard file at $guard"; exit 1; }
  while IFS= read -r file; do
    found=$(sed -E 's/global::Xunit\.(Assert|Fact|Theory|InlineData|MemberData)//g' "$file" | grep -nE "$short") &&
      bare+="$file:${found//$'\n'/$'\n'$file:}"$'\n'
    names=$(awk '
      /^namespace / { space = $2; sub(/;.*/, "", space) }
      /^public .*class / { type = $0; sub(/.* class /, "", type); sub(/[^A-Za-z0-9_].*/, "", type) }
      /^ *\[global::Xunit\.(Fact|Theory)/ { tests++; waiting = 1; next }
      waiting && /^    public .*\(/ {
        name = $0; sub(/\(.*/, "", name); sub(/.* /, "", name)
        print space "." type "." name; read++; waiting = 0
      }
      END { exit !(tests > 0 && tests == read) }' "$file") || { echo "::error::Cannot read the tests in $file"; exit 1; }
    expected+="$names"$'\n'
  done <<< "$files"
done

if [ -n "$bare" ]; then
  echo "::error::Write global::Xunit.Assert and [global::Xunit.Fact] in a guard file, not the short names"
  printf '%s' "$bare"
  exit 1
fi

# An attribute for the whole assembly can put a test framework of one's own in place of xUnit's, which then reports
# tests as passed without running them. Only the database fixture needs one. git grep exits 1 when it finds nothing.
whole=$(git grep -nE '\[[[:space:]]*(assembly|module)[[:space:]]*:' -- 'src/**/*.cs' 'tests/**/*.cs' \
  ':!tests/Tokama.Tests/Infrastructure/PostgresFixture.cs') || [ "$?" -eq 1 ]
if [ -n "$whole" ]; then
  echo "::error::An attribute for a whole assembly or module can switch the guard tests off"
  printf '%s\n' "$whole"
  exit 1
fi

# One line for each result: the outcome and the method, without a theory's arguments. "<" is never inside a value.
outcomes_of() {
  awk 'BEGIN { RS = "<" } /^UnitTestResult / {
    name = $0; sub(/.* testName="/, "", name); sub(/[("].*/, "", name)
    outcome = $0; sub(/.* outcome="/, "", outcome); sub(/".*/, "", outcome)
    print outcome, name }' "$1"
}
seen=""
names=""
for result in "${results[@]}"; do
  lines=$(outcomes_of "$result")
  [ -n "$lines" ] || { echo "::error::No test result in $result"; exit 1; }
  seen+="$lines"$'\n'
  # Once for each file: a theory has a line for each row.
  names+="$(awk '{ print $2 }' <<< "$lines" | sort -u)"$'\n'
done

twice=$(grep . <<< "$names" | sort | uniq -d)
if [ -n "$twice" ]; then
  echo "::error::Tests that ran in two shares"
  printf '%s\n' "$twice"
  exit 1
fi

failed=0
while IFS= read -r test; do
  outcomes=$(awk -v test="$test" '$2 == test { print $1 }' <<< "$seen" | sort -u)
  if [ "$outcomes" != "Passed" ]; then
    echo "::error::$test: ${outcomes:-did not run}" | tr '\n' ' '; echo
    failed=1
  fi
done <<< "${expected%$'\n'}"
[ "$failed" -eq 0 ] || exit 1
echo "Guard tests: all $(grep -c . <<< "$expected") ran and passed."
