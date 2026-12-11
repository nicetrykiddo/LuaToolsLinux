# LuaToolsLinux

A native Linux desktop port of [LuaTools](https://github.com/madoiscool/LuaTools), built with Avalonia and .NET 8. It provides Home, Add, Manage, Builds, Depots, Mode, Fixes, Downloads, Plugin, and Settings pages, plus 29 translations. The [feature and test record](LINUX.md) distinguishes implemented features from live verification.

This feature branch adds a scoped Steam Library panel, offline achievements/stat/playtime editing, a rootless portable installer and release update checks. The Store panel works without a separate Steam UI framework. The desktop app and Steam controls share Lua files, settings and saved builds; Steam still performs game installation and launching.

## Portable install on Linux x64

The feature branch can build a self-contained archive with the pinned native depot helper. **No public release has been published yet.** After the first tagged release, download the installer asset and let it fetch the latest stable archive and matching SHA-256 file:

```sh
curl -fsSLO https://github.com/nicetrykiddo/LuaToolsLinux/releases/latest/download/install-portable.sh
bash install-portable.sh --latest
~/.local/bin/luatools-linux --doctor
```

The installer needs no root access, refuses unrelated installation folders, and preserves settings and Steam files on uninstall. It requires native Steam and systemd user services for automatic overlay startup. See [portable setup and limits](LINUX.md#rootless-install-steam-deck-and-immutable-linux).

## Install on Arch Linux or CachyOS

These instructions are for x86_64 desktop installations of Arch Linux and CachyOS. Use the native Steam package (not Flatpak). The AUR recipe is in this repository; it has **not** been published to AUR yet.

1. Open a terminal and install the build prerequisites (this also updates your system):

```sh
sudo pacman -Syu --needed base-devel git
```

If Steam is not already installed, install it from your package manager:

```sh
sudo pacman -S --needed steam
```

2. Clone, build and install LuaToolsLinux as your normal user. Do not run `makepkg` with sudo; it will request elevated permissions when needed.

```sh
git clone https://github.com/nicetrykiddo/LuaToolsLinux.git
cd LuaToolsLinux/packaging/aur
makepkg -si
luatools-linux
```

After `git pull`, run `makepkg -si` from `packaging/aur` again. The recipe builds the latest **committed** checkout revision. It does not package uncommitted working-tree changes. The build needs the .NET 10 SDK for the depot helper; the installed app runs on .NET 8. `makepkg -si` installs the declared build and runtime dependencies through pacman as needed. `base-devel` must already be installed. SteamOS/Steam Deck is not covered by these desktop installation instructions.

For development without installing a package:

```sh
dotnet run --project src/LuaToolsGui -c Release
```

The development build requires the .NET 8 SDK. To build the depot helper as well, install a .NET SDK version 9 or newer and run `bash scripts/build-linux-depot-helper.sh`.

## First run

On a fresh Linux desktop launch, LuaTools automatically detects Steam, configures the packaged Store integration and installs the pinned, SHA-256-verified slsteam-moon native integration when no existing backend is detected. This third-party module is installed as the current user, not by the overlay service or as root. Existing backends are left intact. If Steam is running, exit it normally and setup resumes automatically while LuaTools is open. Setup errors can be retried or skipped; account sign-in remains manual.

### Steam Store integration

On Arch, the installed background service integrates LuaTools **into each game's Steam Store page**, immediately above its purchase section. There is no floating LuaTools window or extra terminal setup. The former bottom-right popup has been deleted; Linux uses the Steam-session service for Store and Library controls. A newly installed version can replace an outdated running service without restarting Steam. Open **Steam → Store → any game's page** and look for the LuaTools controls alongside Steam's purchase actions. The packaged overlay runs only during a native Steam session. At desktop login the existing systemd user manager watches Steam's PID-file changes; no resident LuaTools process is needed while Steam is closed. Launch LuaTools once after installing to activate the watcher immediately. A running Steam session may need one restart after first-time browser setup.

- **Add game** checks available manifest providers, lets you choose a source, downloads and imports the Lua and depot manifest files, and reports progress. A saved **lua.tools sign-in** is needed for downloads. You can also import a local Lua, ZIP, or depot manifest.
- **Versions** switches saved Lua builds and shows recent dated build IDs from SteamDB's read-only RSS; the desktop **Builds** page uses the exact same feed. Open full history when older records are absent. Build IDs alone are not depot manifest IDs, so downloading arbitrary historical builds is not yet automated. **Depots** lists installed and pinned manifests, with missing-manifest synchronization.
- **Fixes** shows applied local fixes and lets you revert them. It also shows an on-demand online catalog; confirmed fix actions use the desktop download scheduler and install journal.
- **Downloads** shows manifest import/synchronization and Steam download status. A successful Store source import registers imported depot metadata in the existing SLSsteam configuration and sends `reloadlua` and `install|APPID|0` through SLSsteam's local API. **Install with LuaTools** retries that step for an already imported game, including one imported from a local file. LuaTools reports **started** only after Steam shows actual download or staging progress. No separate installer CLI is invoked. **Remove from LuaTools** deletes imported Lua data while leaving Steam game files alone.

Steam remains responsible for account access, game installation and launching. The Store panel shows desktop download status, but the Store and desktop do not share every active download queue. A small selected-game Library panel is available on recognized native Steam details views. It was tested live on the current Steam client; other layouts still need validation. The integration does not modify Steam's internal React state.

For diagnostics only, use `luatools-linux --doctor` or `luatools-linux --setup-overlay`. Neither command is needed for everyday imports.

The Linux **Mode** page supports slsteam-moon integration and leaves SteamFlipper installations untouched. Steam Store integration and a complete game launch were manually verified with an earlier external backend; the independent SLSsteam handoff still needs a fresh live install test.

1. Start Steam and sign in with the account you intend to use.
2. Start `luatools-linux` from the application menu or terminal. Use **Settings** to confirm the detected Steam directory.
3. Use **Add** to search for an app or import a supported local file. The result banner tells you whether the file download and import succeeded. **Manage** shows files managed by LuaTools; an entry there alone does not prove a Steam install will work.
4. Use **Downloads** to follow jobs. Pause and Resume apply to supported depot jobs; other jobs can be cancelled or removed.
5. Use **Mode** to review or manually repair the native integration and start Steam through its managed launcher. **Plugin** provides manual Store integration repair. The Steam account still needs access to an app for a normal Steam install.

Run `luatools-linux --doctor` for a **read-only** report of the Steam path, integration files, and whether a known integration module is loaded in the running Steam process. It does not change Steam or test account access. See [Linux setup, paths, and troubleshooting](LINUX.md).

## What is different here?

This port combines a desktop client and Steam Store controls without requiring an extra Steam UI framework. The feature branch adds a selected-game Library panel, offline game-data editing, a rootless installer and a bounded Steam install retry. [The implementation comparison](COMPARISON.md) discusses other Linux approaches without claiming unverified feature parity.

## Current limits

- The SLSsteam-native installer has API, configuration, safety and UI tests. A new end-to-end live install using only this backend is still pending. SLSsteam itself, Steam and working depot metadata remain required. This project does not bundle third-party native plugins.
- The AUR recipe is local; no `yay -S` package exists until it is submitted.
- CloudRedirect is hidden on Linux. Wine is needed for Windows-only helper programs.
- No public portable release exists yet. The release workflow and update path need a tagged release and live update validation. See [LINUX.md](LINUX.md) for the detailed record.

## Build and test

```sh
dotnet test tests/LuaToolsGui.Tests -c Release
dotnet run --project src/LuaToolsGui -c Release -- --smoke-test
```

The smoke test needs a desktop session or Xvfb. It checks page loading, not game installation. Contributions that change Steam integration should include a reproducible, access-authorized live test and update the feature record.

## Credits and license

LuaTools originated with [madoiscool](https://github.com/madoiscool/LuaTools). Linux integration is informed by [slsteam-moon](https://github.com/swwayps/slsteam-moon), [luatools-moon](https://github.com/swwayps/luatools-moon), and [Lumen](https://github.com/swwayps/lumen). The depot helper is [DepotDownloaderMod](https://github.com/SteamAutoCracks/DepotDownloaderMod). See [LICENSE](LICENSE) for this repository's MIT license; external components retain their own licenses.

[LuaTools website](https://lua.tools/) · [Discord](https://discord.gg/luatools)
