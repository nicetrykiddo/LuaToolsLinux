#!/usr/bin/env bash
set -euo pipefail

# Build the cross-platform upstream downloader from a pinned commit. The fork's published
# release currently contains a Windows executable only; this package must use a Linux build.
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
destination="${1:-$root/src/LuaToolsGui/tools/depotdownloader}"
if [[ -x "$destination/DepotDownloaderMod" && "${2:-}" != "--rebuild" ]]; then
  printf 'Native depot helper is already built at %s\n' "$destination/DepotDownloaderMod"
  exit 0
fi
if ! dotnet --list-sdks | awk -F. '$1 >= 9 { found=1 } END { exit !found }'; then
  printf 'Building the depot helper requires a .NET SDK version 9 or newer. Install it, then rerun this script.\n' >&2
  exit 1
fi
scratch="$(mktemp -d)"
trap 'rm -rf "$scratch"' EXIT
name="$(od -An -N12 -tu1 /dev/urandom | awk '{for (i=1;i<=NF;i++) printf "%c", 97+($i%26)}')"
git init -q "$scratch/source"
git -C "$scratch/source" -c "http.userAgent=$name" -c http.version=HTTP/1.1 \
  fetch --depth=1 https://github.com/SteamAutoCracks/DepotDownloaderMod.git \
  906a40987751e0c3425b27f5fadf049acdb89e0e
git -C "$scratch/source" checkout --detach FETCH_HEAD
mkdir -p "$destination"
dotnet publish "$scratch/source/DepotDownloader/DepotDownloaderMod.csproj" \
  -c Release -r linux-x64 --self-contained true -o "$destination"
"$destination/DepotDownloaderMod" --version
