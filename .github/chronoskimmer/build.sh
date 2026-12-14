#!/usr/bin/env bash
set -euo pipefail

godot=$1
archive=$2

dotnet build Chronoskimmer.sln -c Release -p:UseSts2ReferencePackage=true
"$godot" --headless --editor --import
dotnet publish Chronoskimmer.csproj -c Release --no-restore \
  -p:UseSts2ReferencePackage=true -p:InstallMod=false "-p:GodotPath=$godot"

package=artifacts/Chronoskimmer
for file in Chronoskimmer.dll Chronoskimmer.json Chronoskimmer.pck; do
  test -s "$package/$file"
done
python3 -c 'import json,sys; d=json.load(open(sys.argv[1])); assert d["id"]=="Chronoskimmer" and d["has_dll"] and d["has_pck"]' \
  "$package/Chronoskimmer.json"
test "$(head -c 4 "$package/Chronoskimmer.pck")" = GDPC
(
  cd artifacts
  zip -q "$archive" Chronoskimmer/Chronoskimmer.{dll,json,pck}
)
unzip -t "$archive"
