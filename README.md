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

### Steam Store integration

On Arch, the installed background service integrates LuaTools **into each game's Steam Store page**, immediately above its purchase section. There is no floating LuaTools window or extra terminal setup. The former bottom-right popup has been deleted; the Linux desktop's legacy injector is disabled, and a newly installed version can replace an outdated running service without restarting Steam. Open **Steam → Store → any game's page** and look for the LuaTools controls alongside Steam's purchase actions. A running Steam session may need one restart after installing the package.

- **Add game** checks available manifest providers, lets you choose a source, downloads and imports the Lua and depot manifest files, and reports progress. A saved **lua.tools sign-in** is needed for downloads. You can also import a local Lua, ZIP, or depot manifest.
- **Versions** switches saved Lua builds and shows recent dated build IDs from SteamDB's read-only RSS; the desktop **Builds** page uses the exact same feed. Open full history when older records are absent. Build IDs alone are not depot manifest IDs, so downloading arbitrary historical builds is not yet automated. **Depots** lists installed and pinned manifests, with missing-manifest synchronization.
- **Fixes** shows applied local fixes and lets you revert them; the online fix catalog and patch application still require the desktop app.
- **Downloads** shows this game's manifest import/synchronization and offers Steam's own Downloads view. If the optional [STM](https://gitlab.com/stmproject/stm) CLI is installed, the **Install via STM** button in Steam Store or the desktop Add/Builds pages sends the currently imported Lua to the native STM handoff without showing a terminal. The same small status record is visible in both interfaces. STM must already be configured with its SLSsteam backend; **staging isn't proof that the Steam download started**.

Steam remains responsible for account access, game installation and launching. The desktop app and Store integration share settings, installed Lua files, depot cache and saved builds. **Their active download queues are not yet a single shared live queue**, and Library page integration is still planned; this is specifically for game Store pages. These boundaries are deliberate rather than pretending the Steam client exposes an official customization API.

For diagnostics only, use `luatools-linux --doctor` or `luatools-linux --setup-overlay`. Neither command is needed for everyday imports.

The optional Linux **Mode** page offers verified slsteam-moon v3.0 integration and leaves SteamFlipper installations untouched. Game installation and launch still require a real Steam test.

1. Start Steam and sign in with the account you intend to use.
2. Start `luatools-linux` from the application menu or terminal. Use **Settings** to confirm the detected Steam directory.
3. Use **Add** to search for an app or import a supported local file. The result banner tells you whether the file download and import succeeded. **Manage** shows files managed by LuaTools; an entry there alone does not prove a Steam install will work.
4. Use **Downloads** to follow jobs. Pause and Resume apply to supported depot jobs; other jobs can be cancelled or removed.
5. If you use an optional Linux Steam integration, configure it on **Mode** and restart Steam through its managed launcher. **Plugin** configures the optional store-page overlay. The Steam account still needs access to an app for a normal Steam install.

Run `luatools-linux --doctor` for a **read-only** report of the Steam path, integration files, and whether a known integration module is loaded in the running Steam process. It does not change Steam or test account access. See [Linux setup, paths, and troubleshooting](LINUX.md).

## What is different here?

This fork keeps a full desktop client and has a local Arch package recipe, a native depot helper, a Lua vault/build switcher, a download queue, and a service test suite. It is not yet proven better overall than the alternatives. [The sourced comparison](COMPARISON.md) covers [luatools-moon](https://github.com/swwayps/luatools-moon), [Water's desktop port](https://gitlab.com/waterguyjp/luatools-linux), [STM](https://gitlab.com/stmproject/stm), and older forks without inventing untested feature parity.

## Current limits

- The optional STM native-install bridge has mock-process and UI tests. A complete add → Steam install → game launch test has not passed on this port. STM's source is AGPL-3.0, so this bridge invokes the separately installed executable instead of vendoring its code or native plugins.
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
