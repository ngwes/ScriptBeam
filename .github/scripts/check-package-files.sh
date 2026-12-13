#!/usr/bin/env bash
# Usage: check-package-files.sh <packages folder> <version>
#
# Fails unless the folder holds exactly two .nupkg files: ScriptBeam.<version>.nupkg and
# ScriptBeam.Authoring.<version>.nupkg.
set -euo pipefail

if [ "$#" -ne 2 ]; then
  echo "::error::Usage: $0 <packages folder> <version>"
  exit 2
fi
packages=$1
version=$2
expected=("ScriptBeam.$version.nupkg" "ScriptBeam.Authoring.$version.nupkg")

failed=0
for name in "${expected[@]}"; do
  if [ ! -f "$packages/$name" ]; then
    echo "::error::$name is not in $packages."
    failed=1
  fi
done

shopt -s nullglob
for path in "$packages"/*.nupkg; do
  name=${path##*/}
  if [ "$name" != "${expected[0]}" ] && [ "$name" != "${expected[1]}" ]; then
    echo "::error::$name is in $packages, but only ${expected[0]} and ${expected[1]} are expected."
    failed=1
  fi
done

if [ "$failed" -eq 0 ]; then
  echo "$packages holds exactly ${expected[0]} and ${expected[1]}."
fi
exit "$failed"
