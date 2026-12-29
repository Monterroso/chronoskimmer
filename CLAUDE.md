# Chronoskimmer

Slay the Spire 2 character mod (C#, .NET 9, Godot 4.5.1 .NET). PR and development guidelines:

@design/core-prompt.md

## Playtest issues

When a session starts from a playtest issue, do the following.

1. **Inputs:** you can't download issue attachments (`github.com/user-attachments/...`) yourself. The `Playtest inputs` workflow copies the issue text and every attachment, unchanged, to the branch `playtest-input/issue-<N>`. It is deleted automatically later. If the issue has attachments, wait for that branch (up to 10 minutes), then read it in a separate folder outside the repo:
   ```bash
   for i in $(seq 40); do git ls-remote --exit-code --heads origin playtest-input/issue-<N> >/dev/null && break; sleep 15; done
   git fetch origin playtest-input/issue-<N> && git worktree add --detach <scratch>/input FETCH_HEAD
   ```
   `manifest.json` lists the saved files and any that failed. Unzip ZIPs into their own empty folder and read every file. If the branch never appears or a download failed, say so in the PR.
2. **Base branch:** `main`. Playtest work is merged into `main`, so the numbered `review/chronoskimmer-playtest-*` branches are out of date and are not used as bases.
   ```bash
   git fetch origin main && git checkout -b claude/issue-<N> origin/main
   ```
   Push to `claude/issue-<N>` and open the draft PR against `main`. If the issue builds on an earlier PR that is merged into another branch but not yet into `main`, include that PR's commits and say so in the PR. You have already read this file.
3. **Scope:** change only the mod files: `Chronoskimmer/`, `ChronoskimmerCode/`, `design/`, `README.md`, `Chronoskimmer.csproj`, `Chronoskimmer.json`, `Chronoskimmer.sln`, `Sts2PathDiscovery.props`, `export_presets.cfg` and `project.godot`, plus this file when an issue asks for a change to it.
4. **Build:** the environment already has `dotnet` and `godot` installed. Don't download them again. Run these from the repo root:
   ```bash
   dotnet build Chronoskimmer.sln -c Release -p:UseSts2ReferencePackage=true
   godot --headless --editor --import
   dotnet publish Chronoskimmer.csproj -c Release --no-restore -p:UseSts2ReferencePackage=true -p:InstallMod=false -p:GodotPath="$(command -v godot)"
   ```
   `artifacts/Chronoskimmer/` must contain non-empty `Chronoskimmer.dll`, `Chronoskimmer.json` and `Chronoskimmer.pck`. The `.pck` must start with `GDPC`. Package the ZIP from inside `artifacts/` so the archive holds a `Chronoskimmer/` folder:
   ```bash
   cd artifacts && zip -q Chronoskimmer-issue-<N>.zip Chronoskimmer/Chronoskimmer.{dll,json,pck}
   ```
5. **Release:** you can't create releases yourself. Only after the build and these checks pass, push the branch, open the draft PR, then start the `Playtest release` workflow. It rebuilds `claude/issue-<N>`, publishes the `playtest-issue-<N>` prerelease with the ZIP, and comments the link on the issue:
   ```bash
   gh api -X POST repos/Monterroso/chronoskimmer/actions/workflows/playtest-release.yml/dispatches -f ref=main -f 'inputs[issue]=<N>'
   ```
   Check the run with `gh api 'repos/Monterroso/chronoskimmer/actions/runs?event=workflow_dispatch&per_page=1'`. When it succeeds, add the release link `https://github.com/Monterroso/chronoskimmer/releases/tag/playtest-issue-<N>` to the PR. If the dispatch is refused or the run fails, say so in the PR and the notification: the owner can run it from the Actions tab. Start it again after pushing new commits to the branch: it replaces the release. If the local build fails, open the draft PR anyway, don't start the workflow, and put the error in the PR.
6. **Clean up:** after the build, delete the Godot `.import` and `.uid` files it generated (`git clean -f -- '*.import' '*.uid'`). Don't commit them.
7. Never merge a PR.
