#!/usr/bin/env bash
# Usage: check-tag-form.sh
#
# Fails unless RELEASE_TAG has the form of a release tag: "v" followed by a version major.minor.patch, with an optional
# prerelease part, as in v1.2.0 or v1.2.0-preview.1. The numbers have no leading zeros and there is no build metadata
# ("+..."), so the version is written exactly as in the names of the package files.
set -euo pipefail
export LC_ALL=C

# Writes a value in a workflow command as GitHub expects: % and line breaks escaped, so a value cannot start a command
escape() {
  local value=${1//'%'/%25}
  value=${value//$'\r'/%0D}
  printf '%s' "${value//$'\n'/%0A}"
}

if [ -z "${RELEASE_TAG:-}" ]; then
  echo "::error::RELEASE_TAG is not set: there is no tag to check."
  exit 2
fi

number='(0|[1-9][0-9]*)'
identifier='[0-9A-Za-z-]+'
form="^v$number\\.$number\\.$number(-$identifier(\\.$identifier)*)?\$"
if [[ ! $RELEASE_TAG =~ $form ]]; then
  echo "::error::The tag '$(escape "$RELEASE_TAG")' is not of the form v<version>, as in v1.2.0 or v1.2.0-preview.1."
  exit 1
fi
echo "The tag $RELEASE_TAG has the form v<version>."
