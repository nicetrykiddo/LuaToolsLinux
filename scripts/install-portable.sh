#!/usr/bin/env bash
set -euo pipefail

usage() {
  echo "Usage: bash scripts/install-portable.sh <official-linux-x64.tar.gz> | --uninstall" >&2
  exit 2
}
[[ $# -eq 1 ]] || usage
[[ $EUID -ne 0 || ${LUATOOLS_CI_TEST_ROOT:-0} == 1 ]] || { echo "Use your normal account; do not run this installer as root." >&2; exit 1; }

data_root="${XDG_DATA_HOME:-$HOME/.local/share}"
config_root="${XDG_CONFIG_HOME:-$HOME/.config}"
dest="$data_root/luatools-linux"
bin="$HOME/.local/bin"
launcher="$bin/luatools-linux"
desktop="$data_root/applications/luatools-linux.desktop"
unit_dir="$config_root/systemd/user"
path_unit="$unit_dir/luatools-steam-session.path"
service_unit="$unit_dir/luatools-steam-session.service"

units() {
  if [[ ${LUATOOLS_SKIP_SYSTEMD:-0} != 1 ]] && command -v systemctl >/dev/null 2>&1; then
    systemctl --user "$@" || return 1
  fi
}

if [[ $1 == --uninstall ]]; then
  units disable --now luatools-steam-session.path >/dev/null 2>&1 || true
  units stop luatools-steam-session.service >/dev/null 2>&1 || true
  rm -f "$path_unit" "$service_unit" "$desktop"
  if [[ -f $launcher ]] && grep -q 'LuaToolsLinux portable launcher' "$launcher"; then
    rm -f "$launcher"
  fi
  [[ ! -L $dest ]] && rm -rf -- "$dest"
  units daemon-reload >/dev/null 2>&1 || true
  echo "Portable app and its startup units removed. Steam files and user settings were kept."
  exit 0
fi

archive="$(realpath -- "$1")"
[[ -r $archive ]] || { echo "Cannot read archive: $archive" >&2; exit 1; }
case "$archive" in *.tar.gz) ;; *) usage;; esac
if [[ -f "$archive.sha256" ]]; then
  (cd "$(dirname "$archive")" && sha256sum --check --status "$(basename "$archive").sha256") || {
    echo "Archive checksum mismatch; refusing to install." >&2; exit 1;
  }
fi
if [[ -L $dest ]]; then echo "Installation target is a symlink; refusing to overwrite it." >&2; exit 1; fi
if [[ -e $launcher ]] && ! grep -q 'LuaToolsLinux portable launcher' "$launcher"; then
  echo "An unrelated ~/.local/bin/luatools-linux already exists. Move it manually first." >&2
  exit 1
fi
while IFS= read -r entry; do
  case "$entry" in
    /*|../*|*/../*|*/..) echo "Archive contains an unsafe path: $entry" >&2; exit 1 ;;
  esac
done < <(tar -tzf "$archive")
# A malicious archive symlink could escape the staging directory during extraction.
while IFS= read -r metadata; do
  case "$metadata" in
    l*|h*) echo "Archive contains symlink/hardlink entries; refusing to install." >&2; exit 1;;
  esac
done < <(tar -tvzf "$archive")
mkdir -p "$data_root" "$bin" "$(dirname "$desktop")" "$unit_dir"
staging="$(mktemp -d "$data_root/.luatools-stage.XXXXXX")"
trap 'rm -rf -- "$staging"' EXIT
tar -xzf "$archive" -C "$staging" --no-same-owner --no-same-permissions
for required in LuaTools Assets/store-native.js tools/depotdownloader/DepotDownloaderMod; do
  [[ -f $staging/$required ]] || {
    echo "Not a complete Linux x64 release; missing $required." >&2; exit 1;
  }
done
chmod +x "$staging/LuaTools" "$staging/tools/depotdownloader/DepotDownloaderMod"
backup=''
if [[ -d $dest ]]; then
  backup="$dest.old.$(date +%s)"
  mv -- "$dest" "$backup"
fi
if ! mv -- "$staging" "$dest"; then
  [[ -z $backup ]] || mv -- "$backup" "$dest"
  exit 1
fi
trap - EXIT
[[ -z $backup ]] || rm -rf -- "$backup"
cat > "$launcher" <<'EOF'
#!/bin/sh
# LuaToolsLinux portable launcher
exec "${XDG_DATA_HOME:-$HOME/.local/share}/luatools-linux/LuaTools" "$@"
EOF
chmod +x "$launcher"
cat > "$desktop" <<EOF
[Desktop Entry]
Type=Application
Name=LuaTools Linux
Exec=$launcher %u
Icon=$dest/Assets/icon.png
Terminal=false
Categories=Game;
MimeType=x-scheme-handler/luatools;
EOF
cat > "$path_unit" <<'EOF'
[Unit]
Description=LuaTools Steam session monitor

[Path]
PathChanged=%h/.steam/steam.pid
Unit=luatools-steam-session.service

[Install]
WantedBy=default.target
EOF
cat > "$service_unit" <<'EOF'
[Unit]
Description=LuaTools Steam overlay service
After=graphical-session.target

[Service]
Type=simple
ExecStart=%h/.local/bin/luatools-linux --overlay-service --steam-session
Restart=no
EOF
if ! units daemon-reload >/dev/null 2>&1 ||
    ! units enable --now luatools-steam-session.path >/dev/null 2>&1; then
  echo "User systemd startup not available. You can run: $launcher --setup-overlay" >&2
elif [[ -f $HOME/.steam/steam.pid ]]; then
  units start --no-block luatools-steam-session.service >/dev/null 2>&1 || true
fi
echo "Installed rootlessly at $dest"
echo "Run $launcher --doctor, then $launcher --setup-overlay. Restart Steam if browser controls are missing."
