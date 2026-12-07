#!/usr/bin/env bash
set -euo pipefail
# Minimal Fedora/Arch CI containers lack a usable non-root login. Confirm
# the production root guard, then use the isolated test-only bypass for fixture paths.
if [[ $EUID -eq 0 ]]; then
  if bash scripts/install-portable.sh --uninstall >/dev/null 2>&1; then
    echo "Refused-to-run-as-root check failed" >&2; exit 1
  fi
  export LUATOOLS_CI_TEST_ROOT=1
fi
root="$(mktemp -d)"
trap 'rm -rf "$root"' EXIT
mkdir -p "$root/payload/Assets" "$root/payload/tools/depotdownloader" "$root/home"
printf '#!/bin/sh\nexit 0\n' > "$root/payload/LuaTools"
printf '#!/bin/sh\nexit 0\n' > "$root/payload/tools/depotdownloader/DepotDownloaderMod"
touch "$root/payload/Assets/store-native.js" "$root/payload/Assets/icon.png"
chmod +x "$root/payload/LuaTools" "$root/payload/tools/depotdownloader/DepotDownloaderMod"
tar -C "$root/payload" -czf "$root/release.tar.gz" .
sha256sum "$root/release.tar.gz" > "$root/release.tar.gz.sha256"
export HOME="$root/home"
export XDG_DATA_HOME="$root/home/share"
export XDG_CONFIG_HOME="$root/home/config"
export LUATOOLS_SKIP_SYSTEMD=1
bash scripts/install-portable.sh "$root/release.tar.gz"
test -x "$HOME/.local/bin/luatools-linux"
test -f "$XDG_DATA_HOME/luatools-linux/Assets/store-native.js"
test -f "$XDG_CONFIG_HOME/systemd/user/luatools-steam-session.path"
test -f "$XDG_DATA_HOME/applications/luatools-linux.desktop"
mkdir -p "$XDG_CONFIG_HOME/LuaToolsGui"
touch "$XDG_CONFIG_HOME/LuaToolsGui/user-settings.json"
bash scripts/install-portable.sh --uninstall
test ! -e "$HOME/.local/bin/luatools-linux"
test ! -d "$XDG_DATA_HOME/luatools-linux"
test ! -f "$XDG_CONFIG_HOME/systemd/user/luatools-steam-session.path"
test -f "$XDG_CONFIG_HOME/LuaToolsGui/user-settings.json"
# A symlink in the archive must never be extracted, even if the top-level paths look safe.
ln -s /etc/passwd "$root/payload/unsafe-link"
tar -C "$root/payload" -czf "$root/bad.tar.gz" .
if bash scripts/install-portable.sh "$root/bad.tar.gz" >/dev/null 2>&1; then
  echo "Rejected-symlink check failed" >&2; exit 1
fi
echo "Portable install, startup, uninstall and archive validation tests passed."
