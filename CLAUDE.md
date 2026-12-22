# Chronoskimmer

Slay the Spire 2 character mod (C#, .NET 9, Godot 4.5.1 .NET). PR and development guidelines:

@design/core-prompt.md

## Playtest issues

When a session starts from a playtest issue, do the following.

1. **Base branch:** the newest numbered playtest branch.
   ```bash
   git ls-remote --heads origin | sed -n 's#.*refs/heads/\(review/chronoskimmer-playtest-[0-9][0-9-]*\)$#\1#p' | sort -V | tail -1
   ```
   Create `claude/issue-<N>` from it. Push there, and open the draft PR against the base branch. This file and `.github/` exist only on `main`. You have already read this file.
2. **Scope:** change only the mod files: `Chronoskimmer/`, `ChronoskimmerCode/`, `design/`, `README.md`, `Chronoskimmer.csproj`, `Chronoskimmer.json`, `Chronoskimmer.sln`, `Sts2PathDiscovery.props`, `export_presets.cfg` and `project.godot`.
3. **Build:** the environment already has `dotnet` and `godot` installed. Don't download them again. Run these from the repo root:
   ```bash
   dotnet build Chronoskimmer.sln -c Release -p:UseSts2ReferencePackage=true
   godot --headless --editor --import
   dotnet publish Chronoskimmer.csproj -c Release --no-restore -p:UseSts2ReferencePackage=true -p:InstallMod=false -p:GodotPath="$(command -v godot)"
   ```
   `artifacts/Chronoskimmer/` must contain non-empty `Chronoskimmer.dll`, `Chronoskimmer.json` and `Chronoskimmer.pck`. The `.pck` must start with `GDPC`. Package the ZIP from inside `artifacts/` so the archive holds a `Chronoskimmer/` folder:
   ```bash
   cd artifacts && zip -q Chronoskimmer-issue-<N>.zip Chronoskimmer/Chronoskimmer.{dll,json,pck}
   ```
4. **Release:** only after the build and these checks pass, publish a prerelease tagged `playtest-issue-<N>` on the issue branch, with the ZIP attached. Link it from the PR. If the build fails, open the draft PR anyway, attach no ZIP, and put the error in the PR.
5. Never merge a PR.
