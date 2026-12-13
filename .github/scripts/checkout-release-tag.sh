#!/usr/bin/env bash
# Usage: checkout-release-tag.sh <scripts folder>
#
# Checks out the commit of the tag RELEASE_TAG, detached, in the repository of the current directory, and writes that
# commit as the step output "commit" when GITHUB_OUTPUT is set.
#
# Before the checkout, with git alone and nothing of the tagged commit run, it fails unless the tag has the form
# v<version> (check-tag-form.sh), is in the clone, and its commit is on the main branch: MAIN_REF,
# refs/remotes/origin/main by default. So the only code checked out, and later built and run, is code of main.
#
# It also copies the scripts of its own folder, those of the commit checked out until then, to the folder given: the
# steps that follow run those copies, and never a script of the tagged commit.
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

  local main_ref=${MAIN_REF:-refs/remotes/origin/main}
  if ! git rev-parse --verify --quiet "$main_ref^{commit}" > /dev/null; then
    fail "$main_ref is not in the clone, so the commit of the tag $RELEASE_TAG cannot be checked against main."
  fi
  local status=0
  git merge-base --is-ancestor "$commit" "$main_ref" || status=$?
  if [ "$status" -eq 1 ]; then
    fail "The commit $commit of the tag $RELEASE_TAG is not on main ($main_ref): only a commit of main is released."
  elif [ "$status" -ne 0 ]; then
    fail "Checking whether the commit $commit of the tag $RELEASE_TAG is on main ($main_ref) failed."
  fi
  echo "The commit $commit of the tag $RELEASE_TAG is on main."

  mkdir -p "$scripts"
  cp "$here"/*.sh "$scripts"/

  git -c advice.detachedHead=false checkout --quiet --detach "$commit"
  echo "Checked out the commit $commit of the tag $RELEASE_TAG."
  if [ -n "${GITHUB_OUTPUT:-}" ]; then
    echo "commit=$commit" >> "$GITHUB_OUTPUT"
  fi
}

# All of the script is read before it runs, since the checkout can change or remove this file
main "$@"
exit
