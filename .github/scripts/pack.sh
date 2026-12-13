#!/usr/bin/env bash
# Usage: pack.sh <packages folder>
#
# Packs ScriptBeam and ScriptBeam.Authoring in Release into the folder given, as a CI build, then checks that no
# assembly in them carries a path of the runner. Run from the root of the repository.
set -euo pipefail

if [ "$#" -ne 1 ]; then
  echo "::error::Usage: $0 <packages folder>"
  exit 2
fi
packages=$1

dotnet pack src/ScriptBeam -c Release -o "$packages" -p:ContinuousIntegrationBuild=true
dotnet pack src/ScriptBeam.Authoring -c Release -o "$packages" -p:ContinuousIntegrationBuild=true
bash "$(dirname "$0")/check-runner-paths.sh" "$packages"
