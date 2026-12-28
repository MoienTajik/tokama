#!/usr/bin/env bash
# Fails when a tracked file can change the build without being named below.
#
# MSBuild, the compiler, NuGet and the dotnet command read some files only because of their name or place:
# Directory.Build.props, nuget.config, global.json, <project>.csproj.user, obj/<project>.csproj.*.targets,
# MSBuild.rsp, .editorconfig. Such a file can switch off the banned-API rule (RS0030) or drop a guard test from
# the test project, and no test can report its own removal. So this check runs in CI before anything is restored
# or built (.github/workflows/ci.yml, step "Check build-control files").
#
# The tools look for those files by kind (rule 3) or in the folder of a project or solution file and the folders
# above it (rule 4). In those places every tracked file must be on the allow-list, so a file name that a later
# SDK starts to read fails here without a change to this script. A solution file can also name a project file
# anywhere (rule 5).
#
# It reads the git index, not the working tree: `git add` a new file, then run
#   bash .github/scripts/check-build-files.sh
#
# The allow-list is the `allowed` array. A new entry needs a decision on an issue first, and the pull request that adds it gets a security review. Never add an entry only to make CI pass.
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"

# Full paths from the repository root, compared with case.
allowed=(
  .config/dotnet-tools.json
  .dockerignore
  .editorconfig
  .gitignore
  Directory.Build.props
  Directory.Packages.props
  Tokama.sln
  compose.yaml
  global.json
  install.sh
  src/Tokama.Web/Dockerfile
  src/Tokama.Web/Properties/launchSettings.json
  src/Tokama.Web/Tokama.Web.csproj
  src/Tokama/BannedSymbols.txt
  src/Tokama/Tokama.csproj
  tests/Tokama.Tests/Tokama.Tests.csproj
)

# Rule 3: kinds of file that the tools read without being asked to. Matched at any depth, without case.
kinds=(props targets rsp user editorconfig globalconfig config nuspec ruleset '*proj' projitems sln slnx slnf)

# Rule 4: in a build folder these kinds are free: source files (the architecture tests check them) and documents.
free='\.(cs|cshtml|md)$'

failed=0
report() {
  if [ -n "$2" ]; then
    echo "::error::$1"
    printf '%s\n' "$2"
    failed=1
  fi
}

all=$(git -c core.quotePath=false ls-files)

# 0. git puts a path in quotes when it holds a control character, a quote or a backslash. The rules below
#    cannot read such a path.
report "Tracked files with a name that git must quote" "$(printf '%s\n' "$all" | grep '^"' || true)"

# 1. A tracked file that .gitignore ignores was added with `git add -f`. The user's own ignore file is left out,
#    so the result is the same on every machine.
ignored=$(git -c core.excludesFile=/dev/null ls-files --cached --ignored --exclude-standard)
report "Tracked files that .gitignore ignores" "$ignored"

# 2. Build output folders. The architecture tests skip <project>/bin and <project>/obj, and MSBuild imports
#    obj/<project>.csproj.*.props and .targets. This rule does not depend on .gitignore.
output=$(git ls-files -- ':(icase,glob)**/bin/**' ':(icase,glob)**/obj/**')
report "Tracked files in a bin or obj folder" "$output"

# 3. Build-control kinds, at any depth.
by_kind=$(git -c core.quotePath=false ls-files -- "${kinds[@]/#/:(icase)*.}")

# 4. Build folders: the folder of every project or solution file and each folder above it up to the root, and
#    every folder named .config or Properties.
projects=$(git -c core.quotePath=false ls-files -- ':(icase)*.*proj' ':(icase)*.sln' ':(icase)*.slnx' ':(icase)*.slnf')
by_place=$(awk -F/ -v free="$free" '
  NR == FNR {
    dir = "."; seen[dir] = 1
    for (i = 1; i < NF; i++) { dir = (i == 1 ? $i : dir "/" $i); seen[dir] = 1 }
    next
  }
  $0 == "" || $0 ~ free { next }
  { dir = "."; if (NF > 1) { dir = $0; sub(/\/[^\/]*$/, "", dir) } }
  seen[dir] || tolower("/" $0) ~ /\/(\.config|properties)\// { print }
' <(printf '%s\n' "$projects") <(printf '%s\n' "$all"))

found=$(printf '%s\n%s\n' "$by_kind" "$by_place" | sort -u)
extra=$(printf '%s\n' "$found" | grep -vxF -f <(printf '%s\n' "${allowed[@]}") | grep -v '^$' || true)
report "Build-control files that need a decision (see the top of this script)" "$extra"

# 5. A solution file can name a project file with any name, and the build runs that file. So every project that
#    an allowed solution file names must be on the allow-list too. A solution folder has no file. This rule
#    reads the .sln format only; an .slnx or .slnf file must not be allowed before this rule can read it.
# The whole line of a solution folder. Anything else that holds "Project(" counts as a project: more text on the line,
# or something in front of it.
folder='^Project\("\{2150E333-8FDC-42A3-9474-1A3956D46DE8\}"\) = "[^"]*", "[^"]*", "\{[0-9A-F-]*\}"$'
named=""
for solution in "${allowed[@]}"; do
  case "$solution" in
    *.sln) ;;
    *.slnx | *.slnf) report "Rule 5 cannot read this kind of solution file" "$solution"; continue ;;
    *) continue ;;
  esac
  # MSBuild ignores white space at the start of a line.
  # A carriage return ends a line for MSBuild too.
  text=$(git show ":$solution" | tr '\r' '\n' | sed 's/^[[:space:]]*//')
  base=""
  case "$solution" in */*) base="${solution%/*}/" ;; esac
  # A line that does not have the usual form stays as it is, so it is reported.
  paths=$(printf '%s\n' "$text" | grep -aF 'Project(' | grep -avE "$folder" |
    sed -E 's/^Project\("[^"]*"\) = "[^"]*", "([^"]*)", "[^"]*"$/\1/' | tr '\\' '/' | sed "s|^|$base|" || true)
  named=$(printf '%s\n%s\n' "$named" "$paths")
done
unlisted=$(printf '%s\n' "$named" | grep -vxF -f <(printf '%s\n' "${allowed[@]}") | grep -v '^$' || true)
report "Projects that a solution file names and that are not on the allow-list" "$unlisted"

[ "$failed" -eq 0 ] || exit 1
echo "Build-control files: ok."
