#!/usr/bin/env bash
# Usage: checkout-release-tag.sh <scripts folder>
#
# Checks out the commit of the tag RELEASE_TAG, detached, in the repository of the current directory. Fails unless the
# tag has the form v<version> (check-tag-form.sh) and is in the clone.
#
# Before that, it copies the scripts of its own folder, those of the commit checked out until then, to the folder
# given: the steps that follow run those copies, and never a script of the tagged commit.
set -euo pipefail

fail() {
  echo "::error::$1"
  exit 1
}

main() {
  if [ "$#" -ne 1 ]; then
    echo "::error::Usage: $0 <scripts folder>"
    exit 2
  fi
  local scripts=$1
  local here
  here=$(dirname "$0")

  bash "$here/check-tag-form.sh"

  local commit
  if ! commit=$(git rev-parse --verify --quiet "refs/tags/$RELEASE_TAG^{commit}"); then
    fail "The tag $RELEASE_TAG does not exist. Push the tag $RELEASE_TAG on the commit of main to release, then run the workflow again."
  fi

  mkdir -p "$scripts"
  cp "$here"/*.sh "$scripts"/

  git -c advice.detachedHead=false checkout --quiet --detach "$commit"
  echo "Checked out the commit $commit of the tag $RELEASE_TAG."
}

# All of the script is read before it runs, since the checkout can change or remove this file
main "$@"
exit
