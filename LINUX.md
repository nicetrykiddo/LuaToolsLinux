# LuaTools Linux rewrite

A separate native frontend using the original upstream repository as its base, not the experimental Linux fork. The original Windows project remains unchanged.

## Run

Install .NET 8 SDK and xdg-utils (on Arch: dotnet-sdk-8.0 and xdg-utils).

```sh
dotnet run --project src/LuaToolsLinux
```

## Feature scope

| Page | Native implementation |
| --- | --- |
| Home | Steam discovery and local library summary |
| Add | App ID or store URL lookup, official Steam install handoff |
| Manage | Search local library, inspect build and size, launch, open folder, verify |
| Depots | Read-only installed depot and manifest metadata |
| Downloads | Local download byte snapshot and official Downloads handoff |
| Fixes | Steam file integrity verification |
| Mode | Official Steam settings and Proton configuration guidance |
| Settings | Folder picker, automatic detection, persistent XDG config |
| Plugin | Explicitly unsupported Windows loader |
| Updates | Link to project releases; no automatic installation |

This is not full Windows feature parity. No Windows DLL loaders, DRM-removal, license bypass, unauthorized depot fetching, or third-party crack installers are included. Steam remains responsible for account access, installation and repair. The app never executes imported metadata or edits Steam manifests. Local download byte counts are snapshots, not live speed or queue state.

## Checks

```sh
dotnet build src/LuaToolsLinux/LuaToolsLinux.csproj -c Release
dotnet run --project tests/LuaToolsLinux.Tests -c Release
```

The smoke-test program checks KeyValues parsing, path validation, malformed metadata, multiple Steam libraries, depots, download counters and safe app ID parsing. CI runs the same commands. GUI navigation, the folder picker and the external Steam URI handlers still need a real Linux desktop smoke test.
