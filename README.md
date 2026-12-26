# LuaToolsLinux

A native Linux desktop port of [LuaTools](https://github.com/madoiscool/LuaTools), built with Avalonia and .NET 8. It provides Home, Add, Manage, Builds, Depots, Mode, Fixes, Downloads, Plugin, and Settings pages, plus 29 translations. The [feature and test record](LINUX.md) distinguishes implemented features from live verification.

LuaTools includes offline editing for achievements, stats and playtime, a rootless installer and release update checks. The Store panel works without a separate Steam UI framework. The desktop app and Steam controls share Lua files, settings and saved builds; Steam still performs game installation and launching.

## Portable install on Linux x64

The self-contained archive includes the pinned native depot helper. **No public release has been published yet.** After the first tagged release, download the installer asset and let it fetch the latest stable archive and matching SHA-256 file:

```sh
curl -fsSLO https://github.com/nicetrykiddo/LuaToolsLinux/releases/latest/download/install-portable.sh
bash install-portable.sh --latest
~/.local/bin/luatools-linux --doctor
```

The installer needs no root access, refuses unrelated installation folders, and preserves settings and Steam files on uninstall. It requires native Steam and systemd user services for automatic overlay startup. See [portable setup and limits](LINUX.md#rootless-install-steam-deck-and-immutable-linux).

## Install on Arch Linux or CachyOS

**One command (native Steam, Arch/CachyOS x86_64):**

```sh
curl -fsSL https://raw.githubusercontent.com/nicetrykiddo/LuaToolsLinux/main/scripts/install-arch.sh | bash
```

Read [the installer source](scripts/install-arch.sh) before executing downloaded scripts. It builds the latest committed LuaTools `main` as your normal user, installs the official SLSsteam Arch release through pacman, checks the release asset against its GitHub-published SHA-256 digest, and sets up the Steam browser integration. It never edits your installed games or kills Steam. Fully exit Steam first; the installer asks you to quit if it is running.

**Why this also handles existing installations:** The Arch package installs `/usr/lib/libSLSsteam.so`, while standalone SLSsteam launchers may load `~/.local/share/SLSsteam/SLSsteam.so`. The installer atomically synchronizes a **real file** in the user directory (not a cross-runtime symlink), saving a timestamped backup of the previous module. It preserves existing customized Steam desktop entries. On a fresh install it adds an ordinary Steam launcher that loads the user copy. Launch Steam through that entry, or run `~/.local/bin/luatools-steam`.

After Steam starts, check `luatools-linux --doctor` and `ls -l /tmp/SLSsteam.API`. A clean doctor report alone does not prove SLSsteam initialized or that a game is installed. If a future Steam client update changes its signatures, the current SLSsteam release may still need an upstream compatibility fix. This installer cannot invent one.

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

On first launch, LuaTools detects native Steam and configures the packaged Store overlay. Install SLSsteam separately if you want to use its local install API. The **Mode** page shows whether LuaTools found an upstream launcher and links to the [SLSsteam setup guide](https://github.com/AceSLS/SLSsteam/wiki/Installation).

### Steam Store integration

On Arch, the installed background service integrates LuaTools **into each game's Steam Store page**, immediately above its purchase section. There is no floating LuaTools window or extra terminal setup. The former bottom-right popup has been deleted; Linux uses the Steam-session service for Store controls. A newly installed version can replace an outdated running service without restarting Steam. Open **Steam → Store → any game's page** and look for the LuaTools controls alongside Steam's purchase actions. The packaged overlay runs only during a native Steam session. At desktop login the existing systemd user manager watches Steam's PID-file changes; no resident LuaTools process is needed while Steam is closed. Launch LuaTools once after installing to activate the watcher immediately. A running Steam session may need one restart after first-time browser setup.

- **Add game** checks available manifest providers, lets you choose a source, downloads and imports the Lua and depot manifest files, and reports progress. A saved **lua.tools sign-in** is needed for downloads. You can also import a local Lua, ZIP, or depot manifest.
- **Versions** switches saved Lua builds and shows recent dated build IDs from SteamDB's read-only RSS; the desktop **Builds** page uses the exact same feed. Open full history when older records are absent. Build IDs alone are not depot manifest IDs, so downloading arbitrary historical builds is not yet automated. **Depots** lists installed and pinned manifests, with missing-manifest synchronization.
- **Fixes** loads the online catalog when opened. It shows installed fixes and offers rollback. Confirmed online actions use the desktop download queue and rollback records.
- **Downloads** shows manifest import and Steam download progress. After a successful game Lua import, LuaTools safely adds that App ID to SLSsteam's `AdditionalApps` list (preserving a backup and existing settings), so Steam can expose it in its native Library. This is separate from downloading or owning the game. Steam may need a Library refresh or restart for it to appear; Steam remains responsible for native installation. Manifest-only bundles and DLC imports do not automatically register full games. **Versions → Open in Steam Library** opens the Steam details page. **Remove from LuaTools** deletes imported Lua and saved builds while preserving Steam game files and external configuration.

Steam remains responsible for account access, game installation and launching. The Store panel shows desktop download status, but the Store and desktop do not share every active download queue. The Library uses Steam’s native list and game pages. LuaTools does not create a second collection.

Use **Settings → Run diagnostics** or `luatools-linux --doctor` to identify the build, application directory and watcher status. Run `luatools-linux --setup-overlay` to enable or repair the overlay.

The [Steam test record](tasks/todo.md) distinguishes prior sessions from the upstream migration checks.

1. Start Steam and sign in with the account you intend to use.
2. Start `luatools-linux` from the application menu or terminal. Use **Settings** to confirm the detected Steam directory.
3. Use **Add** to search for an app or import a supported local file. The result banner tells you whether the file download and import succeeded. **Manage** shows files managed by LuaTools; an entry there alone does not prove a Steam install will work.
4. Use **Downloads** to follow jobs. Pause and Resume apply to supported depot jobs; other jobs can be cancelled or removed.
5. Use **Mode** to check for an upstream SLSsteam launcher. Use **Plugin** to configure or repair the Steam Store overlay.

Run `luatools-linux --doctor` for a **read-only** report of the Steam path, integration files, and whether a known integration module is loaded in the running Steam process. It does not change Steam or test account access. See [Linux setup, paths, and troubleshooting](LINUX.md).

## What is different here?

This port combines a desktop client and Steam Store controls without requiring an extra Steam UI framework. [The implementation comparison](COMPARISON.md) discusses other Linux approaches without claiming unverified feature parity.

## Current limits

- A Steam installation of a pinned version needs an active SLSsteam API and matching upstream `ManifestIds`. Otherwise use **Builds → Download depots** to get the selected version in a separate folder. The LuaTools import setting controls the pins in its own Lua files.
- The AUR recipe is local; no `yay -S` package exists until it is submitted.
- CloudRedirect is hidden on Linux. Wine is needed for Windows-only helper programs.
- No public portable release exists yet. The release workflow and update path need a tagged release and live update validation. See [LINUX.md](LINUX.md) for the detailed record.

## Build and test

```sh
dotnet test tests/LuaToolsGui.Tests -c Release
node --test tests/steam-store-native.test.cjs tests/steam-library-native.test.cjs
bash scripts/test-portable-installer.sh
dotnet run --project src/LuaToolsGui -c Release -- --smoke-test
```

The smoke test needs a desktop session or Xvfb. It checks page loading, not game installation. Contributions that change Steam integration should include a reproducible, access-authorized live test and update the feature record.

## Credits and license

LuaTools originated with [madoiscool](https://github.com/madoiscool/LuaTools). The optional native Linux integration uses [upstream SLSsteam](https://github.com/AceSLS/SLSsteam). The depot helper is [DepotDownloaderMod](https://github.com/SteamAutoCracks/DepotDownloaderMod). See [LICENSE](LICENSE) for the MIT license. External components retain their own licenses.

[LuaTools website](https://lua.tools/) · [Discord](https://discord.gg/luatools)


## Local saves when Steam Cloud denies an upload

While the Steam overlay service runs, LuaTools checks the last 64 KiB of Steam’s cloud log for an upload ending in **Access Denied** within the past day. It keeps the five latest automatic ZIPs per game under `~/.local/share/LuaTools/backups/<AppID>/` (or the corresponding XDG data directory). Steam can still report the failed upload. These copies stay on this computer.

To make a separate copy, close the game and use **Store → Versions → Back up saves locally**, or **Back up locally** in the game's desktop save dialog. For Terraria you can also run `luatools-linux --backup-saves 105600`. Manual backups stay until you remove them.

The built-in backup includes Steam’s local `userdata/<account>/<AppID>/remote` folder when a single profile is present. For native Terraria it also includes `Terraria/Players` and `Terraria/Worlds` in the local data directory. Other saves outside those folders, including separate Proton prefixes, need a game-specific backup or Ludusavi. The built-in limit is 512 MiB and 10,000 files. Symbolic links are skipped.

To recover a Terraria world or character, exit the game and Steam, copy the current save folders somewhere safe, and extract the ZIP into a separate folder. Copy the selected files from the extracted `Terraria/Players` or `Terraria/Worlds` into their matching local folders. Keep the safety copy until you verify the save in game.
