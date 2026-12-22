#!/usr/bin/env bash
# Publish (or replace) the playtest-issue-<N> prerelease for a built ZIP.
set -euo pipefail

archive=$1
tag="playtest-issue-$ISSUE"
run_url="$GITHUB_SERVER_URL/$GITHUB_REPOSITORY/actions/runs/$GITHUB_RUN_ID"
release_url="$GITHUB_SERVER_URL/$GITHUB_REPOSITORY/releases/tag/$tag"

pr=$(gh api "repos/$GITHUB_REPOSITORY/pulls?head=${GITHUB_REPOSITORY_OWNER}:claude/issue-$ISSUE&state=all" \
  --jq '.[0].html_url // ""')
notes=$(mktemp)
{
  printf 'Playtest build for issue #%s, built from `claude/issue-%s` at %s.\n\n' "$ISSUE" "$ISSUE" "$COMMIT"
  [[ -n "$pr" ]] && printf 'Review the changes: %s\n\n' "$pr"
  printf 'Install the Slay the Spire 2 beta and a compatible BaseLib. Extract the ZIP into the game’s mods folder, '
  printf 'keeping the three files together in the Chronoskimmer folder.\n\n'
  printf 'Built against the pinned game reference package. In-game behavior needs playtesting. [Build log](%s)\n' "$run_url"
} > "$notes"

# A rebuild after new commits replaces the old release so the tag matches the build.
if gh release view "$tag" --repo "$GITHUB_REPOSITORY" > /dev/null 2>&1; then
  gh release delete "$tag" --repo "$GITHUB_REPOSITORY" --cleanup-tag --yes
fi
gh release create "$tag" "$archive" --repo "$GITHUB_REPOSITORY" --target "$COMMIT" \
  --title "Chronoskimmer playtest for issue #$ISSUE" --notes-file "$notes" --prerelease

comment=$(mktemp)
printf 'Playtest build ready: [download the ZIP](%s) (commit %s). [Build log](%s)\n' \
  "$release_url" "${COMMIT:0:7}" "$run_url" > "$comment"
gh api "repos/$GITHUB_REPOSITORY/issues/$ISSUE/comments" -F "body=@$comment" > /dev/null
printf '[Playtest download](%s)\n' "$release_url" >> "$GITHUB_STEP_SUMMARY"
