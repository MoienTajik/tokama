#!/usr/bin/env bash
# Makes the zip of the Chrome extension that is uploaded to the Chrome Web Store.
#
# usage: package-extension.sh <tag> <zip>
#
# The tag must be extension-v<version of extension/manifest.json>. The zip holds the tracked files of extension/ as
# they are (no build, no minifying), without README.md. A test (ExtensionPackageTests) holds it to that.
set -euo pipefail
tag=$1
out=$2
[[ $out == /* ]] || out=$PWD/$out
cd "$(git rev-parse --show-toplevel)/extension"

version=$(jq -er .version manifest.json)
if [ "$tag" != "extension-v$version" ]; then
  echo "::error::The tag $tag does not match the version $version in extension/manifest.json"
  exit 1
fi

rm -f "$out"
git -c core.quotePath=false ls-files -- . ':(exclude)README.md' | zip -X -q "$out" -@
unzip -Z1 "$out"
