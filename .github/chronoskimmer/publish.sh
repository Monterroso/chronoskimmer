#!/usr/bin/env bash
set -euo pipefail

archive=$1
branch="claude/issue-$ISSUE"
tag="playtest-issue-$ISSUE"
run_url="$GITHUB_SERVER_URL/$GITHUB_REPOSITORY/actions/runs/$GITHUB_RUN_ID"
release_url="$GITHUB_SERVER_URL/$GITHUB_REPOSITORY/releases/tag/$tag"

git config user.name 'github-actions[bot]'
git config user.email '41898282+github-actions[bot]@users.noreply.github.com'
gh auth setup-git

existing=$(git ls-remote --heads origin "refs/heads/$branch" | cut -f1)
if [[ -n "$existing" ]]; then
  git fetch --no-tags origin "refs/heads/$branch"
  if [[ "$(git rev-parse 'FETCH_HEAD^')" != "$(git rev-parse HEAD)" ||
        "$(git rev-parse 'FETCH_HEAD^{tree}')" != "$(git write-tree)" ]]; then
    echo "The existing issue branch has a different base or changes. Review it before retrying." >&2
    exit 1
  fi
  commit=$(git rev-parse FETCH_HEAD)
else
  git commit -m "Implement Chronoskimmer playtest issue #$ISSUE"
  commit=$(git rev-parse HEAD)
  git push origin "HEAD:refs/heads/$branch"
fi

notes=$(mktemp)
pr_body=$(mktemp)
{
  printf 'Addresses #%s.\n\n' "$ISSUE"
  printf 'The .NET build and Godot pack export passed. In-game behavior needs playtesting.\n\n'
  printf '[Download the playtest ZIP](%s) · [Build logs](%s)\n' "$release_url" "$run_url"
  if [[ "$MISSING_ATTACHMENTS" != 0 ]]; then
    printf '\n%s detected issue attachment(s) could not be included.\n' "$MISSING_ATTACHMENTS"
  fi
} > "$pr_body"

pr=$(gh pr list --repo "$GITHUB_REPOSITORY" --head "$branch" --state all --json url --jq '.[0].url // ""')
if [[ -z "$pr" ]]; then
  pr=$(gh pr create --repo "$GITHUB_REPOSITORY" --head "$branch" --base "$BASE_BRANCH" \
    --draft --title "Chronoskimmer playtest for issue #$ISSUE" --body-file "$pr_body")
fi
{
  printf 'Automated playtest build for issue #%s. [Review the changes](%s).\n\n' "$ISSUE" "$pr"
  printf 'Install the Slay the Spire 2 beta and the compatible BaseLib and BaseLib Compatibility Helper. '
  printf 'Extract the ZIP into the game’s mods directory. Keep the three files together in the Chronoskimmer folder.\n\n'
  printf 'Built against the pinned game reference package. In-game behavior needs playtesting.\n'
} > "$notes"

existing_tag=$(git ls-remote --tags origin "refs/tags/$tag" | cut -f1)
if [[ -n "$existing_tag" && "$existing_tag" != "$commit" ]]; then
  echo "Release tag $tag already points to another commit." >&2
  exit 1
fi
if release=$(gh release view "$tag" --repo "$GITHUB_REPOSITORY" --json isDraft); then
  if [[ "$(jq -r .isDraft <<< "$release")" == true ]]; then
    gh release upload "$tag" "$archive" --repo "$GITHUB_REPOSITORY" --clobber
    gh release edit "$tag" --repo "$GITHUB_REPOSITORY" --target "$commit" --draft=false --prerelease
  fi
else
  gh release create "$tag" "$archive" --repo "$GITHUB_REPOSITORY" --target "$commit" \
    --title "Chronoskimmer playtest for issue #$ISSUE" --notes-file "$notes" --prerelease
fi
marker='<!-- chronoskimmer-claude-playtest -->'
comments=$(gh api --paginate "repos/$GITHUB_REPOSITORY/issues/$ISSUE/comments" \
  --jq '.[] | select(.user.login == "github-actions[bot]") | .body')
if [[ "$comments" != *"$marker"* ]]; then
  comment=$(mktemp)
  printf '%s\nThe playtest build is ready. [Download the ZIP](%s) or [review the draft PR](%s).\n' \
    "$marker" "$release_url" "$pr" > "$comment"
  gh issue comment "$ISSUE" --repo "$GITHUB_REPOSITORY" --body-file "$comment"
fi
printf '[Draft PR](%s) · [Playtest download](%s)\n' "$pr" "$release_url" >> "$GITHUB_STEP_SUMMARY"
