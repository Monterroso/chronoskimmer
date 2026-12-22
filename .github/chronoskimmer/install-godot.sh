#!/usr/bin/env bash
set -euo pipefail

godot_dir="$RUNNER_TEMP/godot-4.5.1"
mkdir -p "$godot_dir"
cd "$godot_dir"

prefix=Godot_v4.5.1-stable_mono
engine="${prefix}_linux_x86_64.zip"
base_url=https://github.com/godotengine/godot/releases/download/4.5.1-stable
curl --fail --silent --show-error --location --retry 3 -O "$base_url/$engine"
printf '%s  %s\n' b61697dd6921da76e3d2358ab592263dfaae398d0ac1229e82eab7e4a7c36cbf "$engine" |
  sha256sum --check
unzip -q "$engine"
printf 'godot=%s/%s_linux_x86_64/%s_linux.x86_64\n' "$godot_dir" "$prefix" "$prefix" >> "$GITHUB_OUTPUT"
