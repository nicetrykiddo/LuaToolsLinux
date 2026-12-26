#!/usr/bin/env bash
# Bootstrap native Arch/CachyOS Steam + SLSsteam + LuaTools without touching game files.
set -Eeuo pipefail
fail() { printf 'LuaTools install: %s\n' "$*" >&2; exit 1; }
info() { printf '[LuaTools] %s\n' "$*"; }
[[ $EUID -ne 0 ]] || fail 'Run as your normal user, never with sudo.'
[[ $(uname -s) == Linux && $(uname -m) == x86_64 ]] || fail 'Only x86_64 Linux is supported by this installer.'
command -v pacman >/dev/null || fail 'This installer needs Arch/CachyOS pacman. Use the portable installer elsewhere.'
command -v sudo >/dev/null || fail 'sudo is required for system package installation.'
command -v sha256sum >/dev/null || fail 'sha256sum is required.'
# In `curl | bash`, stdin is the script itself. Package prompts must read
# from the user's terminal instead of consuming installer source lines.
exec 3</dev/tty || fail 'Run the installer from an interactive terminal.'

# Do not kill Steam: downloads and active games may be running. A full restart
# is necessary because .so files already mapped into Steam remain unchanged.
if pgrep -u "$(id -u)" -x steam >/dev/null 2>&1; then
  info 'Steam is running. Fully exit Steam from its menu before continuing.'
  if [[ -r /dev/tty ]]; then
    printf 'Press Enter after Steam has exited (Ctrl+C to cancel): ' >/dev/tty
    IFS= read -r _ </dev/tty || fail 'Steam must exit before installation.'
  fi
  pgrep -u "$(id -u)" -x steam >/dev/null 2>&1 && fail 'Steam is still running. Quit it and rerun the command.'
fi

info 'Installing Arch build prerequisites (official repositories only)…'
sudo pacman -S --needed base-devel git curl jq <&3
for cmd in makepkg git curl jq; do command -v "$cmd" >/dev/null || fail "Missing $cmd"; done
if ! pacman -Q steam >/dev/null 2>&1 && ! pacman -Si steam >/dev/null 2>&1; then
  fail 'The native Steam package is unavailable. Enable the Arch [multilib] repository and sync pacman, then retry.'
fi

work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
release_json="$work/slssteam-release.json"
curl -fLsS --proto '=https' --proto-redir '=https' --retry 2 \
  https://api.github.com/repos/AceSLS/SLSsteam/releases/latest -o "$release_json"
tag=$(jq -er '.tag_name' "$release_json") || fail 'SLSsteam has no latest stable release.'
[[ $tag =~ ^[0-9]{14}$ ]] || fail 'Unexpected SLSsteam release tag.'
asset=SLSsteam-x86_64-Archlinux-release.pkg.tar.zst
url=$(jq -er --arg name "$asset" '.assets[] | select(.name == $name) | .browser_download_url' "$release_json") || fail 'Official SLSsteam Arch package is missing.'
digest=$(jq -er --arg name "$asset" '.assets[] | select(.name == $name) | .digest' "$release_json") || fail 'Official SLSsteam SHA-256 digest is missing.'
[[ $url == "https://github.com/AceSLS/SLSsteam/releases/download/$tag/$asset" ]] || fail 'Unexpected SLSsteam asset URL.'
[[ $digest =~ ^sha256:[[:xdigit:]]{64}$ ]] || fail 'Invalid upstream SHA-256 digest.'
package="$work/$asset"
info "Downloading verified SLSsteam $tag…"
curl -fLsS --proto '=https' --proto-redir '=https' --retry 2 "$url" -o "$package"
printf '%s  %s\n' "${digest#sha256:}" "$package" | sha256sum -c --status || fail 'SLSsteam archive checksum mismatch; nothing installed.'
pkgname=$(pacman -Qp "$package" | awk '{print $1}')
[[ $pkgname == slssteam-git || $pkgname == slssteam ]] || fail "Unexpected package name $pkgname"
info 'Installing/updating SLSsteam with pacman…'
sudo pacman -U "$package" <&3
[[ -f /usr/lib/libSLSsteam.so ]] || fail 'SLSsteam installed without /usr/lib/libSLSsteam.so.'

# Upstream standalone setup.sh uses ~/.local/share/SLSsteam/SLSsteam.so while
# the Arch package installs /usr/lib/libSLSsteam.so. A symlink across SteamRT's
# mount namespace can fail, so make an atomic *real-file copy* instead.
user_sls="$HOME/.local/share/SLSsteam"
[[ ! -L $user_sls ]] || fail "Refusing symlinked SLSsteam directory: $user_sls"
mkdir -p "$user_sls"
module="$user_sls/SLSsteam.so"
if [[ -L $module || ! -f $module ]] || ! cmp -s /usr/lib/libSLSsteam.so "$module"; then
  if [[ -e $module || -L $module ]]; then
    backup="$module.luatools-backup.$(date +%Y%m%d%H%M%S).$$"
    cp -a -- "$module" "$backup"
    info "Backed up old user module to $backup"
  fi
  staged=$(mktemp "$user_sls/.SLSsteam.so.XXXXXX")
  install -m755 /usr/lib/libSLSsteam.so "$staged"
  mv -Tf -- "$staged" "$module"
fi
cmp -s "$module" /usr/lib/libSLSsteam.so || fail 'SLSsteam user module did not synchronize.'

# Fresh users need a reliable Steam entry that loads the module. Do not replace
# a custom per-user steam.desktop. The helper can always be launched explicitly.
mkdir -p "$HOME/.local/bin" "${XDG_DATA_HOME:-$HOME/.local/share}/applications"
launcher="$HOME/.local/bin/luatools-steam"
if [[ ! -e $launcher && ! -L $launcher ]] || grep -Fq '# Managed by LuaToolsLinux install-arch.sh' "$launcher" 2>/dev/null; then
  cat > "$launcher" <<'SH'
#!/bin/sh
# Managed by LuaToolsLinux install-arch.sh
exec env LD_AUDIT="$HOME/.local/share/SLSsteam/SLSsteam.so" /usr/bin/steam "$@"
SH
  chmod 755 "$launcher"
else
  info "Custom launcher at $launcher preserved; launch Steam via the SLSsteam desktop entry."
fi
user_desktop="${XDG_DATA_HOME:-$HOME/.local/share}/applications/steam.desktop"
if [[ ! -e $user_desktop && ! -L $user_desktop && -f /usr/share/applications/steam.desktop && -x $launcher ]]; then
  # Replace only the Steam executable for normal launches and desktop actions.
  awk -v wrapper="$launcher" '/^Exec=(steam|\/usr\/bin\/steam)([[:space:]]|$)/ {
    sub(/^Exec=(steam|\/usr\/bin\/steam)/, "Exec=\"" wrapper "\""); print; next
  } { print }' /usr/share/applications/steam.desktop > "$user_desktop"
  info "Installed Steam launcher at $user_desktop"
elif [[ -f $user_desktop ]]; then
  info 'Existing Steam desktop override kept (including any old SLSsteam wrapper).'
fi

info 'Building LuaToolsLinux from the latest committed main branch…'
git clone --depth 1 --branch main https://github.com/nicetrykiddo/LuaToolsLinux.git "$work/LuaToolsLinux"
(cd "$work/LuaToolsLinux/packaging/aur" && makepkg -si --cleanbuild <&3)
command -v luatools-linux >/dev/null || fail 'LuaTools package installed, but launcher is not on PATH.'
info 'Configuring Steam browser marker and overlay watcher…'
disabled_overlay="${XDG_CONFIG_HOME:-$HOME/.config}/autostart/luatools-overlay.desktop"
if [[ -f $disabled_overlay ]] &&
    grep -Eiq '^[[:space:]]*Hidden[[:space:]]*=[[:space:]]*true[[:space:]]*
info 'Installation complete. Start Steam using the Steam/LuaTools shortcut, then verify:'
info 'luatools-linux --doctor ; ls -l /tmp/SLSsteam.API'
luatools-linux --doctor
 "$disabled_overlay"; then
  info 'Overlay was explicitly disabled in your settings; keeping it disabled.'
else
  luatools-linux --setup-overlay ||
    info 'Overlay setup needs a graphical user session. Retry: luatools-linux --setup-overlay'
fi
info 'Installation complete. Start Steam using the Steam/LuaTools shortcut, then verify:'
info 'luatools-linux --doctor ; ls -l /tmp/SLSsteam.API'
luatools-linux --doctor
