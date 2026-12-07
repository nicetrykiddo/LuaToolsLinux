#!/usr/bin/env bash
set -euo pipefail
# Distro containers launch their steps as root; exercise the real unprivileged path.
if [[ $EUID -eq 0 ]]; then
  exec su -s /bin/bash nobody -c "cd '$PWD' && bash scripts/test-portable-installer.sh"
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
echo "Portable install, startup and uninstall tests passed."
