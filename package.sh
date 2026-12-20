#!/usr/bin/env bash
# Builds a Release DLL and packs the Nexus Mods archive: dist/ValheimVR-<version>.zip
# Layout matches the README: extract into the Valheim folder (next to valheim.exe).
set -euo pipefail
cd "$(dirname "$0")"
version=$(grep -oP 'Version = "\K[^"]+' Plugin.cs)
dotnet build -c Release "$@"
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
plug="$stage/BepInEx/plugins/ValheimVR"
mkdir -p "$plug"
cp bin/Release/net462/ValheimVR.dll actions.json bindings_knuckles.json README.md LICENSE THIRD_PARTY_LICENSES.md "$plug/"
cp openvr_api.dll "$stage/"
mkdir -p dist
out="$PWD/dist/ValheimVR-$version.zip"
rm -f "$out"
(cd "$stage" && zip -r -X "$out" BepInEx openvr_api.dll)
echo "Created $out"
