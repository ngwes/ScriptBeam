#!/usr/bin/env bash
# Usage: push-packages.sh <packages folder> <version>
#
# Pushes ScriptBeam.<version>.nupkg and ScriptBeam.Authoring.<version>.nupkg, from the folder given, to nuget.org with
# the API key NUGET_API_KEY. With --skip-duplicate, a package already on nuget.org is skipped, so a run that failed
# after pushing one package completes when it is run again. When DOTNET is set, it runs that command in place of dotnet.
set -euo pipefail

if [ "$#" -ne 2 ]; then
  echo "::error::Usage: $0 <packages folder> <version>"
  exit 2
fi
folder=$1
version=$2
dotnet=${DOTNET:-dotnet}
if [ -z "${NUGET_API_KEY:-}" ]; then
  echo "::error::NUGET_API_KEY is not set: there is no API key to push the packages with."
  exit 2
fi

for package in "$folder/ScriptBeam.$version.nupkg" "$folder/ScriptBeam.Authoring.$version.nupkg"; do
  "$dotnet" nuget push "$package" --api-key "$NUGET_API_KEY" \
    --source https://api.nuget.org/v3/index.json --skip-duplicate
done
