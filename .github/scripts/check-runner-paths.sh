#!/usr/bin/env bash
# Usage: check-runner-paths.sh <packages folder>
#
# Fails unless every assembly built here is in its package (ScriptBeam and ScriptBeam.Authoring, in the folder given)
# and none of them contains the path of the workspace, GITHUB_WORKSPACE. Release builds write the paths under the
# repository as /_/, so a path of the runner in an assembly means that mapping no longer works.
set -euo pipefail

if [ "$#" -ne 1 ]; then
  echo "::error::Usage: $0 <packages folder>"
  exit 2
fi
packages=$1
if [ -z "${GITHUB_WORKSPACE:-}" ]; then
  echo "::error::GITHUB_WORKSPACE is not set: there is no workspace path to look for."
  exit 2
fi

contents=$(mktemp -d)
trap 'rm -rf "$contents"' EXIT

unzip -q -o "$packages"/ScriptBeam.[0-9]*.nupkg -d "$contents/engine"
unzip -q -o "$packages"/ScriptBeam.Authoring.[0-9]*.nupkg -d "$contents/authoring"

failed=0
for dll in \
  engine/lib/net10.0/ScriptBeam.dll \
  authoring/analyzers/dotnet/cs/ScriptBeam.Authoring.dll \
  authoring/tools/net10.0/any/ScriptBeam.Authoring.Tool.dll \
  authoring/tools/net10.0/any/ScriptBeam.dll
do
  if [ ! -f "$contents/$dll" ]; then
    echo "::error::$dll is not in its package."
    failed=1
    continue
  fi
  status=0
  grep -q -a -F "$GITHUB_WORKSPACE" "$contents/$dll" || status=$?
  if [ "$status" -eq 0 ]; then
    echo "::error::$dll contains the workspace path $GITHUB_WORKSPACE."
    failed=1
  elif [ "$status" -ne 1 ]; then
    echo "::error::Searching $dll failed."
    failed=1
  fi
done
exit "$failed"
