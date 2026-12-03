# LuaTools Linux

A native .NET 8 desktop application for local Steam library management on Linux.

## Installation

Install the .NET 8 SDK and xdg-utils (Arch Linux: dotnet-sdk-8.0 and xdg-utils).

```sh
dotnet run --project src/LuaToolsLinux
```

## Features

| Page | Function |
| --- | --- |
| Home | Steam discovery and local library summary |
| Add | App ID or store URL lookup, official Steam installation |
| Manage | Search local library, inspect build and size, launch, open folder, verify |
| Depots | Installed depot and manifest metadata |
| Downloads | Local download byte snapshot and Steam Downloads |
| Fixes | Steam file integrity verification |
| Mode | Steam settings and Proton configuration |
| Settings | Folder picker, automatic detection, persistent XDG config |
| Plugin | Windows loader not supported on Linux |

The application uses official Steam operations. It does not modify Steam manifests, install Windows loaders, bypass ownership checks or execute imported metadata. Download counters are local snapshots. Project updates are available through the releases link; automatic updating is not implemented.

## Recovery

Invalid settings are backed up before automatic detection. Unavailable configured Steam directories fall back to discovery for the current session, preserving the configured path. Transient metadata read failures are retried; damaged individual manifests are reported and skipped. Diagnostics are stored under the XDG state directory. Steam files are never silently rewritten.

## Testing

```sh
dotnet build src/LuaToolsLinux/LuaToolsLinux.csproj -c Release
dotnet run --project tests/LuaToolsLinux.Tests -c Release
dotnet run --project src/LuaToolsLinux -c Release -- --smoke-test
```

The final command requires a graphical session and tests navigation without issuing external Steam commands. Real Steam-client actions and desktop-specific folder pickers require interactive testing.
