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
cp scripts/install-portable.sh "$root/payload/install-portable.sh"
chmod +x "$root/payload/LuaTools" "$root/payload/tools/depotdownloader/DepotDownloaderMod"
if [[ $# -gt 0 ]]; then
  cp "$1" "$root/release.tar.gz"
  cp "$1.sha256" "$root/release.tar.gz.sha256"
else
  tar -C "$root/payload" -czf "$root/release.tar.gz" .
  (cd "$root" && sha256sum release.tar.gz > release.tar.gz.sha256)
fi
export HOME="$root/home"
export XDG_DATA_HOME="$root/home/share"
export XDG_CONFIG_HOME="$root/home/config"
export LUATOOLS_SKIP_SYSTEMD=1
bash scripts/install-portable.sh "$root/release.tar.gz"
test -x "$HOME/.local/bin/luatools-linux"
test -f "$XDG_DATA_HOME/luatools-linux/Assets/store-native.js"
test -f "$XDG_CONFIG_HOME/systemd/user/luatools-steam-session.path"
test -f "$XDG_DATA_HOME/applications/luatools-linux.desktop"
if bash scripts/install-portable.sh "$root/release.tar.gz" >/dev/null 2>&1; then
  test -x "$XDG_DATA_HOME/luatools-linux/LuaTools"
else
  echo "Portable upgrade failed" >&2; exit 1
fi
mkdir -p "$XDG_CONFIG_HOME/LuaToolsGui"
touch "$XDG_CONFIG_HOME/LuaToolsGui/user-settings.json"
bash scripts/install-portable.sh --uninstall
test ! -e "$HOME/.local/bin/luatools-linux"
test ! -d "$XDG_DATA_HOME/luatools-linux"
test ! -f "$XDG_CONFIG_HOME/systemd/user/luatools-steam-session.path"
test -f "$XDG_CONFIG_HOME/LuaToolsGui/user-settings.json"
cp "$root/release.tar.gz" "$root/staged-update.tar.gz"
cp "$root/release.tar.gz.sha256" "$root/staged-update.tar.gz.sha256"
bash scripts/install-portable.sh "$root/staged-update.tar.gz" >/dev/null
test -x "$XDG_DATA_HOME/luatools-linux/LuaTools"
bash scripts/install-portable.sh --uninstall >/dev/null
cp "$root/release.tar.gz" "$root/unchecked.tar.gz"
if bash scripts/install-portable.sh "$root/unchecked.tar.gz" >/dev/null 2>&1; then
  echo "Missing-checksum check failed" >&2; exit 1
fi
mkdir -p "$XDG_DATA_HOME/luatools-linux"
touch "$XDG_DATA_HOME/luatools-linux/keep-me"
if bash scripts/install-portable.sh "$root/release.tar.gz" >/dev/null 2>&1 ||
    bash scripts/install-portable.sh --uninstall >/dev/null 2>&1; then
  echo "Unrelated-directory protection failed" >&2; exit 1
fi
test -f "$XDG_DATA_HOME/luatools-linux/keep-me"
rm -r "$XDG_DATA_HOME/luatools-linux"
printf '%064d  release.tar.gz\n' 0 > "$root/staged-update.tar.gz.sha256"
if bash scripts/install-portable.sh "$root/staged-update.tar.gz" >/dev/null 2>&1; then
  echo "Bad-checksum check failed" >&2; exit 1
fi
# Model the two immutable release assets without making a network request.
cp "$root/release.tar.gz" "$root/LuaToolsLinux-linux-x64.tar.gz"
(cd "$root" && sha256sum LuaToolsLinux-linux-x64.tar.gz > LuaToolsLinux-linux-x64.tar.gz.sha256)
mkdir -p "$root/fake-bin"
cat > "$root/fake-bin/curl" <<'EOF'
#!/bin/sh
while [ "$#" -gt 0 ]; do
  case "$1" in -o) output=$2; shift 2;; *) url=$1; shift;; esac
done
case "$url" in
  */LuaToolsLinux-linux-x64.tar.gz) cp "$RELEASE_FIXTURE" "$output" ;;
  */LuaToolsLinux-linux-x64.tar.gz.sha256) cp "$CHECKSUM_FIXTURE" "$output" ;;
  *) exit 1 ;;
esac
EOF
chmod +x "$root/fake-bin/curl"
RELEASE_FIXTURE="$root/LuaToolsLinux-linux-x64.tar.gz" \
  CHECKSUM_FIXTURE="$root/LuaToolsLinux-linux-x64.tar.gz.sha256" \
  PATH="$root/fake-bin:$PATH" bash scripts/install-portable.sh --latest
test -x "$XDG_DATA_HOME/luatools-linux/LuaTools"
bash scripts/install-portable.sh --uninstall
# A symlink in the archive must never be extracted, even if the top-level paths look safe.
ln -s /etc/passwd "$root/payload/unsafe-link"
tar -C "$root/payload" -czf "$root/bad.tar.gz" .
if bash scripts/install-portable.sh "$root/bad.tar.gz" >/dev/null 2>&1; then
  echo "Rejected-symlink check failed" >&2; exit 1
fi
echo "Portable install, startup, uninstall and archive validation tests passed."
