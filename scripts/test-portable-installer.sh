#!/usr/bin/env bash
set -euo pipefail
root="$(mktemp -d)"
trap 'rm -rf "$root"' EXIT
export HOME="$root/home with spaces"
export XDG_DATA_HOME="$HOME/share" XDG_CONFIG_HOME="$HOME/config"
export SYSTEMCTL_LOG="$root/systemctl.log" LUATOOLS_SKIP_SYSTEMD=0
mkdir -p "$root/fake-bin" "$HOME/.steam" "$XDG_DATA_HOME/applications" "$XDG_CONFIG_HOME/systemd/user"
cat > "$root/fake-bin/systemctl" <<'EOF'
#!/bin/sh
echo "$*" >> "$SYSTEMCTL_LOG"
EOF
chmod +x "$root/fake-bin/systemctl"
export PATH="$root/fake-bin:$PATH"
touch "$HOME/.steam/steam.pid"

# Minimal Fedora/Arch CI containers lack a usable non-root login. Confirm
# the production root guard, then use the isolated test-only bypass for fixture paths.
if [[ $EUID -eq 0 ]]; then
  if bash scripts/install-portable.sh --uninstall >/dev/null 2>&1; then
    echo "Refused-to-run-as-root check failed" >&2; exit 1
  fi
  export LUATOOLS_CI_TEST_ROOT=1
fi

make_archive() {
  tar -C "$root/payload" -czf "$root/$1.tar.gz" .
  (cd "$root" && sha256sum "$1.tar.gz" > "$1.tar.gz.sha256")
}

expect_failure() {
  if bash scripts/install-portable.sh "$1" > "$root/error" 2>&1; then
    echo "Unexpected installer success for $1" >&2
    exit 1
  fi
  grep -Fq -- "$2" "$root/error" || { cat "$root/error" >&2; exit 1; }
}

dest="$XDG_DATA_HOME/luatools-linux"
launcher="$HOME/.local/bin/luatools-linux"
desktop="$XDG_DATA_HOME/applications/luatools-linux.desktop"
watcher="$XDG_CONFIG_HOME/systemd/user/luatools-steam-session.path"
service="$XDG_CONFIG_HOME/systemd/user/luatools-steam-session.service"
mkdir -p "$root/payload/Assets" "$root/payload/tools/depotdownloader"
printf '#!/bin/sh\necho first\n' > "$root/payload/LuaTools"
printf '#!/bin/sh\nexit 0\n' > "$root/payload/tools/depotdownloader/DepotDownloaderMod"
touch "$root/payload/Assets/store-native.js" "$root/payload/Assets/library-native.js" "$root/payload/Assets/icon.png"
cp scripts/install-portable.sh "$root/payload/install-portable.sh"
make_archive first
if [[ $# -gt 0 ]]; then
  cp "$1" "$root/release.tar.gz"
  cp "$1.sha256" "$root/release.tar.gz.sha256"
else
  printf '#!/bin/sh\necho second\n' > "$root/payload/LuaTools"
  make_archive release
fi

# These paths can exist without a portable install, e.g. an Arch package override.
for entry in "$desktop" "$watcher" "$service"; do
  echo "custom entry" > "$entry"
  bash scripts/install-portable.sh --uninstall >/dev/null
  expect_failure "$root/first.tar.gz" "$entry"
  grep -Fxq 'custom entry' "$entry"
  rm "$entry"
done
ln -s "$root/preserved" "$desktop"
expect_failure "$root/first.tar.gz" "$desktop"
test ! -e "$root/preserved"
rm "$desktop"
test ! -s "$SYSTEMCTL_LOG"
test ! -e "$dest"
bash scripts/install-portable.sh "$root/first.tar.gz"
test "$("$launcher")" = first
grep -Fxq "Exec=\"$launcher\" %u" "$desktop"
grep -Fxq -- '--user start --no-block luatools-steam-session.service' "$SYSTEMCTL_LOG"
test -f "$watcher"
mkdir -p "$XDG_CONFIG_HOME/LuaToolsGui"
echo 'settings' > "$XDG_CONFIG_HOME/LuaToolsGui/user-settings.json"

# Reject incomplete upgrades before replacing the working app or restarting it.
: > "$SYSTEMCTL_LOG"
rm "$root/payload/Assets/library-native.js"
make_archive incomplete
expect_failure "$root/incomplete.tar.gz" "missing Assets/library-native.js"
touch "$root/payload/Assets/library-native.js"
test "$("$launcher")" = first
test ! -s "$SYSTEMCTL_LOG"

# Upgrade from the old installer's unquoted Exec line while Steam is open.
sed -i '/^Exec=/s/"//g' "$desktop"
bash scripts/install-portable.sh "$root/release.tar.gz"
test -x "$dest/LuaTools"
grep -Fxq -- '--user restart --no-block luatools-steam-session.service' "$SYSTEMCTL_LOG"
if [[ $# -eq 0 ]]; then
  test "$("$launcher")" = second
else
  "$launcher" --doctor > "$root/report"
  grep -Fxq "Application directory: $dest/" "$root/report"
  grep -Fxq 'Overlay autostart: enabled' "$root/report"
fi
test -f "$dest/Assets/library-native.js"
grep -Fxq "Exec=\"$launcher\" %u" "$desktop"
grep -Fxq settings "$XDG_CONFIG_HOME/LuaToolsGui/user-settings.json"

# Preserve an explicit opt-out across upgrades, even with an open Steam session.
mkdir -p "$XDG_CONFIG_HOME/autostart"
disabled="$XDG_CONFIG_HOME/autostart/luatools-overlay.desktop"
printf '[Desktop Entry]\nHidden=true\n' > "$disabled"
: > "$SYSTEMCTL_LOG"
bash scripts/install-portable.sh "$root/release.tar.gz" >/dev/null
test "$(<"$SYSTEMCTL_LOG")" = '--user daemon-reload'
grep -Fxq Hidden=true "$disabled"

# Never remove an edited service or stop units before all ownership checks pass.
cp "$service" "$root/original"
echo "custom entry" >> "$service"
: > "$SYSTEMCTL_LOG"
expect_failure --uninstall "$service"
test ! -s "$SYSTEMCTL_LOG"
grep -Fxq 'custom entry' "$service"
test -x "$launcher"
mv "$root/original" "$service"
bash scripts/install-portable.sh --uninstall
test ! -e "$launcher"
test ! -d "$dest"
test ! -e "$watcher"
test ! -e "$service"
test ! -e "$desktop"
grep -Fxq settings "$XDG_CONFIG_HOME/LuaToolsGui/user-settings.json"
grep -Fxq Hidden=true "$disabled"
rm "$disabled"
cp "$root/release.tar.gz" "$root/staged-update.tar.gz"
cp "$root/release.tar.gz.sha256" "$root/staged-update.tar.gz.sha256"
bash scripts/install-portable.sh "$root/staged-update.tar.gz" >/dev/null
test -x "$dest/LuaTools"
rm "$watcher" "$service"
: > "$SYSTEMCTL_LOG"
bash scripts/install-portable.sh --uninstall >/dev/null
test "$(<"$SYSTEMCTL_LOG")" = '--user daemon-reload'
cp "$root/release.tar.gz" "$root/unchecked.tar.gz"
expect_failure "$root/unchecked.tar.gz" 'Archive checksum file is required'
mkdir -p "$dest"
touch "$dest/keep-me"
expect_failure "$root/release.tar.gz" 'not a LuaTools portable install'
expect_failure --uninstall 'not a LuaTools portable install'
test -f "$dest/keep-me"
rm -r "$dest"
printf '%064d  release.tar.gz\n' 0 > "$root/staged-update.tar.gz.sha256"
expect_failure "$root/staged-update.tar.gz" 'Archive checksum mismatch'
# Model the two immutable release assets without making a network request.
cp "$root/release.tar.gz" "$root/LuaToolsLinux-linux-x64.tar.gz"
(cd "$root" && sha256sum LuaToolsLinux-linux-x64.tar.gz > LuaToolsLinux-linux-x64.tar.gz.sha256)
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
  bash scripts/install-portable.sh --latest
test -x "$dest/LuaTools"
bash scripts/install-portable.sh --uninstall
# A symlink in the archive must never be extracted, even if the top-level paths look safe.
ln -s LuaTools "$root/payload/unsafe-link"
make_archive bad
expect_failure "$root/bad.tar.gz" 'Archive contains symlink/hardlink entries'
echo "Portable install, startup, uninstall and archive validation tests passed."
