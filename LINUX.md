# Linux feature parity

This project is developed as a native Linux application. The original Windows implementation remains available in `src/LuaToolsGui` for reference.

| Windows workflow | Linux implementation | Verification |
| --- | --- | --- |
| Steam installation location | Native and Flatpak detection, manual settings | CI and desktop launch |
| Import `.lua` by app ID | Writes `config/stplug-in/<appid>.lua`, with backups | CI filesystem tests |
| Import `.manifest` | Writes `depotcache/<depot>_<gid>.manifest`, verifies binary identity | CI filesystem tests |
| Import `.zip` | Extracts Lua and manifests, rejects invalid entries | CI filesystem tests |
| Default Lua auto-update | Comments active `setManifestid` lines | CI filesystem tests |
| Build-specific Lua import | Keeps manifest pins for `appid_buildid.lua` | CI filesystem tests |
| Multiple builds | SHA-256 stored copies and activation | CI filesystem tests |
| Add remote source | Queries original manifest availability backend | Live source lookup passed for app `2406770` |
| Download remote source | Authenticated `lua.tools` manifest fetch then local import | Live Luie download imported in an isolated Steam fixture for app `2406770` |
| Discord OAuth / bot code | Session restore, token refresh, and verification before browser success | Saved session refreshed live; interactive sign-in not verified |
| Steam integrations | Detects SteamFlipper, SLSsteam, ACCELA, Millennium files | Filesystem diagnostics only |
| Depot keys for SteamFlipper | Preview, safe write to `config.vdf`, byte-preserving backup | CI fixture tests |
| Installed library browsing | Reads Steam appmanifest and libraryfolders metadata | CI tests |
| Steam file verification | Uses official Steam validation URI | Client handoff not verified |
| Download queue | Steam metadata snapshot and client handoff | Original queue not ported |
| Depot CDN download | Original Windows helper not ported | Unavailable |
| Fixes catalog and installs | Catalog, signed package download, pinned manifest import, reversible fix extraction into installed game | Test fixture verifies apply/revert; live download not verified |
| Plugin install and store overlay | Native integration discovery only | Original Windows DLL not ported |
| Unlocker mode setup | Integration discovery and depot-key syncing | Original Windows installer not ported |
| Auto-updater | Release link | No automatic update |
| Localization | English | Original 29 languages not ported |

The import step writes files, but a Linux Steam integration must be installed and loaded for those files to have an effect inside Steam. Existence checks do not prove that a loader is running. Windows `.dll` hooks cannot be copied to native Linux Steam.

Other providers and app IDs, interactive OAuth completion, fix download, and actual Steam activation still need validation on a real desktop and account. Sessions are stored under the application's private config directory, with Linux file permissions restricted to the current user (0600). These tokens are not encrypted at rest; file permissions are the protection. The Linux importer does not claim success when a source download is rejected.
Diagnostic logs in the private state directory are restricted to the current user as well.

## Run

```sh
git pull
dotnet run --project src/LuaToolsLinux
```

## Test

```sh
dotnet build src/LuaToolsLinux -c Release
dotnet run --project tests/LuaToolsLinux.Tests -c Release
dotnet run --project src/LuaToolsLinux -c Release -- --smoke-test
dotnet run --project src/LuaToolsLinux -c Release -- --smoke-test --app-id 2406770
dotnet run --project tests/LuaToolsLinux.Tests -c Release -- --live-source 2406770
dotnet run --project tests/LuaToolsLinux.Tests -c Release -- --live-import 2406770
```

The GUI smoke commands need a desktop environment. CI runs the navigation test on a virtual display.
The app-specific check is read-only and expects a Lua file for that ID in the detected Steam installation; it reports whether the game itself is installed separately.
The live source check requires an existing signed-in session. It refreshes the session if needed and only queries provider availability; it does not download or import anything.
The live import check downloads the first available source and imports it into a temporary Steam fixture, leaving the user's real Steam files untouched.
