#!/usr/bin/env bash
set -euo pipefail

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
output="${1:-publish/linux-x64}"

bash "$repo/scripts/build-linux-depot-helper.sh"
dotnet publish "$repo/src/LuaToolsGui/LuaToolsGui.csproj" -c Release -r linux-x64 \
  --self-contained true -o "$output"
test -x "$output/LuaTools"
test -x "$output/tools/depotdownloader/DepotDownloaderMod"
test -f "$output/Assets/store-native.js"
test -f "$output/Assets/library-native.js"
