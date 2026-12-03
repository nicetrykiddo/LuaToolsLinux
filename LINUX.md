# LuaTools on Linux

## Arch Linux

The source package draft is in `packaging/aur`. It builds the app and pinned depot helper, installs the required runtime and Podman, and adds a `luatools-linux` desktop launcher. To build and install it locally on Arch:

```sh
cd packaging/aur
makepkg -si
luatools-linux
```

Once the recipe is submitted to AUR, the equivalent command will be `yay -S luatools-linux-git`. The AUR entry has not been published yet. Steam itself is optional at package-install time because users may have native Steam or Flatpak Steam. On first launch, choose the recommended SteamFlipper and plugin setup in the app. SteamFlipper's installer detects the Steam location and can build inside Podman when the host lacks a 32-bit toolchain. The package installer does not edit Steam as root.

The full Avalonia client is in `src/LuaToolsGui`. It keeps the Windows client's pages for Home, Add, Manage, Builds, Depots, Mode, Fixes, Downloads, Plugin and Settings, including the download queue, build switching, fixes catalog, and translations. `src/LuaToolsLinux` remains a smaller native client and test harness.

## Build and run

Install the .NET 8 SDK. The full client uses native Steam, `xdg-open`, `fontconfig` (`fc-cache`), and a clipboard provider (`wl-copy` or `xclip`). Wine is needed only for Windows helper programs such as Steamless and SteamAutoCrack. The depot download helper is built from source with the .NET 9 SDK:

```sh
dotnet build src/LuaToolsGui -c Release
bash scripts/build-linux-depot-helper.sh
dotnet run --project src/LuaToolsGui -c Release
```

To package a self-contained Linux folder, build the depot helper first, then run:

```sh
dotnet publish src/LuaToolsGui -c Release -r linux-x64 --self-contained true -o publish/linux-x64
```

The depot helper script pins the upstream DepotDownloaderMod commit and places its Linux executable in `src/LuaToolsGui/tools/depotdownloader`. This folder is copied into the published client. An existing helper is reused. A fresh build requires the .NET 9 SDK, `git`, and network access.

On a new fontconfig cache, the client runs `fc-cache` before opening the UI. This avoids a first-launch native crash observed on Arch Linux when fontconfig builds its cache inside the Avalonia process.

## Linux integration

Select SteamFlipper on the Mode page to install or update the native Steam integration. It needs the Steam client's files and a matching hook pattern. Imported Lua files go to `config/stplug-in`, and manifests go to `depotcache`. When SteamFlipper is installed and Steam is stopped, LuaTools copies depot keys from imported Lua files into Steam's `config/config.vdf`, keeping a byte-for-byte backup before changes. If Steam is running, restart it from LuaTools after an import so key preparation happens before launch. Existing users can select Custom to manage their own integration.

The Plugin page installs the store overlay into the user's Linux config directory and enables Steam's Chromium debugging port. The mode and plugin installations need a Steam restart to take effect.

## Tested behavior

The full GUI navigation smoke test opens every main page. The test suite covers the full client's model and service logic, including key sync. On this machine, a saved session authenticated against `lua.tools`, the Luie source downloaded `2406770.lua`, and the Lua imported successfully into an isolated Steam fixture. The GUI opened the Bodycam detail view through `luatools://game/2406770`. Plugin installation was also tested in isolated config. These probes did not alter the user's Steam files.

The Bodycam game itself is not installed on this machine, so launch, depot content, and game files could not be verified. On this Steam build, SteamFlipper reports Bodycam's Lua loaded, seven depot IDs injected, and its key hook active; Steam's `GetIsSubscribedApp(2406770)` returns true. Steam's library overview still has no Bodycam card, including after a fresh Steam launch. SteamFlipper reports `Live refresh: unavailable on this Steam build (no pattern for it)`. Direct installation from the Steam library is therefore not yet verified and must not be promised. Other source providers and interactive Discord OAuth also need live validation. The CloudRedirect add-on is currently hidden on Linux. Its former upstream repository is unavailable and the community Linux builds require a different Steam integration; a verified native setup flow is still needed for full parity. The auto-updater only applies AppImage assets when running from an installed AppImage; this fork has no AppImage release yet, and the published folder has no in-place update path.

## Checks

```sh
dotnet test tests/LuaToolsGui.Tests -c Release
dotnet run --project tests/LuaToolsLinux.Tests -c Release
dotnet run --project src/LuaToolsGui -c Release -- --smoke-test
dotnet run --project src/LuaToolsLinux -c Release -- --smoke-test --app-id 2406770
```

The GUI smoke test needs a desktop or Xvfb. The smaller client's app-specific smoke check reports installed Lua and game-folder status independently. It does not modify Steam.

Discord: https://discord.gg/luatools
