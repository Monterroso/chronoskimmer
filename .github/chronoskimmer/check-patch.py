"""Restrict generated changes to the mod's tracked project surface."""
import subprocess
from pathlib import PurePosixPath

project_files = {
    "README.md", "Chronoskimmer.csproj", "Chronoskimmer.json", "Chronoskimmer.sln",
    "Sts2PathDiscovery.props", "export_presets.cfg", "project.godot",
}
project_folders = {"Chronoskimmer", "ChronoskimmerCode", "design"}
changed = subprocess.check_output(["git", "diff", "--cached", "--name-only", "--no-renames", "-z"])
for name in changed.decode("utf-8").split("\0"):
    if not name:
        continue
    path = PurePosixPath(name)
    if name not in project_files and (
        path.parts[0] not in project_folders or any(part.startswith(".") for part in path.parts)
    ):
        raise SystemExit(f"Unexpected change outside the project: {name!r}")

for entry in subprocess.check_output(["git", "ls-files", "--stage", "-z"]).split(b"\0"):
    if entry and entry.split(b" ", 1)[0] not in {b"100644", b"100755"}:
        raise SystemExit("Only regular files are supported in the mod source.")
