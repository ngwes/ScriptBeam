#!/usr/bin/env bash
# Usage: release-version.sh <project>...
#
# Reads the version of each package project given, with MSBuild, and fails unless they all have the same one. Prints
# that version, and writes it as the step output "version" when GITHUB_OUTPUT is set.
#
# When RELEASE_TAG is set, it also fails unless the tag has the form v<version> (check-tag-form.sh) and is "v" followed
# by exactly that version. MSBuild runs code of the commit checked out, so the checks that the tag exists and that its
# commit is on main are made before that commit is checked out, by checkout-release-tag.sh, and not here.
set -euo pipefail

fail() {
  echo "::error::$1"
  exit 1
}

if [ "$#" -lt 1 ]; then
  echo "::error::Usage: $0 <project>..."
  exit 2
fi

if [ -n "${RELEASE_TAG:-}" ]; then
  bash "$(dirname "$0")/check-tag-form.sh"
fi

version=""
first=""
for project in "$@"; do
  if ! value=$(dotnet msbuild "$project" -getProperty:Version); then
    echo "$value"
    fail "Reading the version of $project failed."
  fi
  value=${value//$'\r'/}
  case $value in
    "") fail "$project has no version." ;;
    *[[:space:]]*) fail "Reading the version of $project gave more than one value: $value" ;;
  esac
  if [ -z "$version" ]; then
    version=$value
    first=$project
  elif [ "$value" != "$version" ]; then
    fail "The packages must have the same version, but $first has $version and $project has $value."
  fi
done

if [ -n "${RELEASE_TAG:-}" ]; then
  if [ "$RELEASE_TAG" != "v$version" ]; then
    fail "The tag $RELEASE_TAG does not match the version of the packages, $version: the tag must be v$version."
  fi
  echo "The tag $RELEASE_TAG matches the version of the packages."
fi

echo "$version"
if [ -n "${GITHUB_OUTPUT:-}" ]; then
  echo "version=$version" >> "$GITHUB_OUTPUT"
fi
