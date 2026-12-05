# LuaToolsLinux

A native Linux desktop port of [LuaTools](https://github.com/madoiscool/LuaTools), built with Avalonia and .NET 8. It provides Home, Add, Manage, Builds, Depots, Mode, Fixes, Downloads, Plugin, and Settings pages, plus 29 translations. The [feature and test record](LINUX.md) distinguishes implemented features from live verification.

## Install on Arch Linux

Use native Steam from your package manager. The AUR recipe is in this repository; it has **not** been published to AUR yet.

```sh
git clone https://github.com/nicetrykiddo/LuaToolsLinux.git
cd LuaToolsLinux/packaging/aur
makepkg -si
luatools-linux
```

After `git pull`, run `makepkg -si` from `packaging/aur` again. The recipe builds the latest **committed** checkout revision. It does not package uncommitted working-tree changes. The build needs the .NET 10 SDK for the depot helper; the installed app runs on .NET 8. `makepkg` installs dependencies through pacman after the build.

For development without installing a package:

```sh
dotnet run --project src/LuaToolsGui -c Release
```

The development build requires the .NET 8 SDK. To build the depot helper as well, install a .NET SDK version 9 or newer and run `bash scripts/build-linux-depot-helper.sh`.

## First run

### Steam overlay preview

On Arch, the packaged overlay starts at login and prepares Steam's Store browser integration without opening the desktop window. Open a Steam **Store** page and click **LuaTools** at the bottom-right. If Steam was already running before integration was configured, restart Steam once. This is a **Store-page panel**, not the Shift+Tab in-game overlay.

The desktop app and Steam panel use the same installed Lua files, per-app version pins and settings. Steam still checks account access for downloads. For troubleshooting only, run `luatools-linux --doctor` or `luatools-linux --setup-overlay`. Ordinary users do not need the terminal for imports or manifest synchronization.

The Linux **Mode** page now also offers opt-in **slsteam-moon v3.0** with SHA-256 verified download and current Steam hook pattern verification. Existing SteamFlipper installations are left unchanged rather than overwritten. The Mode installer and actual game launches still need end-to-end Steam testing.


The repo now includes a standalone overlay process. It runs without opening the Avalonia app:

```sh
luatools-linux --overlay-service
```

On Arch, the package starts the Steam overlay automatically at desktop login. Open the app once to start it immediately after installation; Settings has a switch to turn overlay startup on or off. No `systemctl` command is needed. The current preview lists local Steam games **and imported Lua files**, even when an app has not appeared in the Steam library. Expand **Game details** under a game to see its imported Lua file, the depot manifests Steam installed, Lua pins, whether the referenced manifests are in the cache, and local fix history. Search Steam by name or App ID. The panel checks local games first and shows additional Store matches as you type. Filter local games by installation, imported files, or missing manifests. Open **Game details** for Steam links, Fixes, and a copyable report. Play and Install links hand off to Steam, which checks account access. Use **Add files** for a local Lua file, depot manifest, or ZIP bundle. When a Lua file or ZIP bundle replaces an existing Lua, the overlay shows the changed app and depot IDs and manifest pins, then saves a backup before applying the confirmed replacement. Choose **Fixes** to browse and apply fixes in LuaTools. Revert a recorded fix directly under **Game details → Fix history**. Games with imported Lua automatically sync eligible manifests in the background. LuaTools restores valid local cache copies first and uses your saved lua.tools session for missing manifests that match Steam’s installed depot versions. Use **Game details** to check the result or retry, or to switch between saved Lua builds and presets. **Settings** shares the import version and DNS preferences and opens lua.tools sign-in in your browser. **Downloads** opens Steam’s native queue, where Steam handles pause and resume. The separate LuaTools download queue and fix catalog are available in the desktop app. It needs native Steam with browser debugging enabled. The desktop app remains available separately.

1. Start Steam and sign in with the account you intend to use.
2. Start `luatools-linux` from the application menu or terminal. Use **Settings** to confirm the detected Steam directory.
3. Use **Add** to search for an app or import a supported local file. The result banner tells you whether the file download and import succeeded. **Manage** shows files managed by LuaTools; an entry there alone does not prove a Steam install will work.
4. Use **Downloads** to follow jobs. Pause and Resume apply to supported depot jobs; other jobs can be cancelled or removed.
5. If you use an optional Linux Steam integration, configure it on **Mode** and restart Steam through its managed launcher. **Plugin** configures the optional store-page overlay. The Steam account still needs access to an app for a normal Steam install.

Run `luatools-linux --doctor` for a **read-only** report of the Steam path, integration files, and whether a known integration module is loaded in the running Steam process. It does not change Steam or test account access. See [Linux setup, paths, and troubleshooting](LINUX.md).

## What is different here?

This fork keeps a full desktop client and has a local Arch package recipe, a native depot helper, a Lua vault/build switcher, a download queue, and a service test suite. It is not yet proven better overall than the alternatives. [The sourced comparison](COMPARISON.md) covers [luatools-moon](https://github.com/swwayps/luatools-moon), [Water's desktop port](https://gitlab.com/waterguyjp/luatools-linux), [STM](https://gitlab.com/stmproject/stm), and older forks without inventing untested feature parity.

## Current limits

- A complete add → Steam install → game launch test has not passed on this port.
- The AUR recipe is local; no `yay -S` package exists until it is submitted.
- CloudRedirect is hidden on Linux. Wine is needed for Windows-only helper programs.
- The published folder has no automatic in-place updater. See [LINUX.md](LINUX.md) for the detailed record.

## Build and test

```sh
dotnet test tests/LuaToolsGui.Tests -c Release
dotnet run --project src/LuaToolsGui -c Release -- --smoke-test
```

The smoke test needs a desktop session or Xvfb. It checks page loading, not game installation. Contributions that change Steam integration should include a reproducible, access-authorized live test and update the feature record.

## Credits and license

LuaTools originated with [madoiscool](https://github.com/madoiscool/LuaTools). Linux integration is informed by [slsteam-moon](https://github.com/swwayps/slsteam-moon), [luatools-moon](https://github.com/swwayps/luatools-moon), and [Lumen](https://github.com/swwayps/lumen). The depot helper is [DepotDownloaderMod](https://github.com/SteamAutoCracks/DepotDownloaderMod). See [LICENSE](LICENSE) for this repository's MIT license; external components retain their own licenses.

[LuaTools website](https://lua.tools/) · [Discord](https://discord.gg/luatools)
