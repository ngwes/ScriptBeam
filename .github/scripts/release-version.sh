#!/usr/bin/env bash
# Usage: release-version.sh <project>...
#
# Reads the version of each package project given, with MSBuild, and fails unless they all have the same one. Prints
# that version, and writes it as the step output "version" when GITHUB_OUTPUT is set.
#
# When RELEASE_TAG is set, it also fails unless the tag is "v" followed by exactly that version and the commit checked
# out, the tagged one, is on the main branch: MAIN_REF, refs/remotes/origin/main by default.
set -euo pipefail

fail() {
  echo "::error::$1"
  exit 1
}

if [ "$#" -lt 1 ]; then
  echo "::error::Usage: $0 <project>..."
  exit 2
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
  case $RELEASE_TAG in
    v*) ;;
    *) fail "The tag $RELEASE_TAG does not start with v: for version $version the tag must be v$version." ;;
  esac
  if [ "$RELEASE_TAG" != "v$version" ]; then
    fail "The tag $RELEASE_TAG does not match the version of the packages, $version: the tag must be v$version."
  fi

  main_ref=${MAIN_REF:-refs/remotes/origin/main}
  if ! git rev-parse --verify --quiet "$main_ref^{commit}" > /dev/null; then
    fail "$main_ref is not in the clone, so the tagged commit cannot be checked against main."
  fi
  commit=$(git rev-parse HEAD)
  status=0
  git merge-base --is-ancestor "$commit" "$main_ref" || status=$?
  if [ "$status" -eq 1 ]; then
    fail "The tagged commit $commit is not on main ($main_ref)."
  elif [ "$status" -ne 0 ]; then
    fail "Checking whether the tagged commit $commit is on main ($main_ref) failed."
  fi
  echo "The tag $RELEASE_TAG matches the version of the packages, and its commit $commit is on main."
fi

echo "$version"
if [ -n "${GITHUB_OUTPUT:-}" ]; then
  echo "version=$version" >> "$GITHUB_OUTPUT"
fi
