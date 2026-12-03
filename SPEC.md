# Spec: LuaTools-linux

## Objective

Port LuaTools (Windows WPF desktop client for Steam AppID/lua management) to Linux as a cross-platform .NET 8 app using Avalonia UI, publishing as a GitHub fork at `fitzypopper/LuaTools-linux`.

The app manages Steam manifest/lua configurations (`stplug-in`), depot downloads, Denuvo fixes, and settings on Linux Steam installations.

## Capability Map

| Module id | Responsibility | Depends on |
|---|---|---|
| `avalonia-shell` | Avalonia UI shell, navigation, tray, theming | — |
| `platform-abstraction` | Steam detection, paths, protocol, secrets (Linux) | — |
| `core-services` | Settings, Cache, Steam file I/O, LuaInstaller, LuaVault, SteamLibrary | platform-abstraction |
| `download-engine` | DownloadQueue, ManifestJobFactory, DepotDownloader, HTTP file download | core-services |
| `unlocker-modes` | OST/BST modes (LD_PRELOAD `.so` injection on Linux) | core-services |
| `plugin-cdp` | Plugin installer, CefInjector, HttpServer (CDP-based store injection) | core-services |
| `views` | All 15 Avalonia views + ViewModels | all above |

**Build order:** platform-abstraction → core-services → download-engine → unlocker-modes → plugin-cdp → avalonia-shell → views

## Tech Stack

- **.NET 8** (LTS, `net8.0` not `net8.0-windows`)
- **Avalonia 11.2+** (cross-platform XAML UI framework, replaces WPF)
- **Avalonia.Diagnostics** (dev only)
- **CommunityToolkit.Mvvm 8.4.2** (keep — platform-neutral)
- **Microsoft.Extensions.Hosting 10.0.9** (keep — platform-neutral)
- **Markdig** (replace Markdig.Wpf with plain Markdig for markdown rendering)
- **Avalonia.Themes.Fluent** (replaces WPF-UI's Mica/Fluent theme)
- Remove: Velopack (Windows-only), WPF-UI, VirtualizingWrapPanel, System.Security.Cryptography.ProtectedData (DPAPI)
- Add: **Avalonia.Fonts.Inter** (built-in), **BTCPayServer.RotationDetector** or custom XDG paths

## Commands

```bash
# Build
dotnet build src/LuaToolsGui/LuaToolsGui.csproj

# Run
dotnet run --project src/LuaToolsGui/LuaToolsGui.csproj

# Test
dotnet test tests/LuaToolsGui.Tests/LuaToolsGui.Tests.csproj
```

## Project Structure

```
LuaTools-linux/
├── src/LuaToolsGui/
│   ├── LuaToolsGui.csproj        # net8.0, Avalonia
│   ├── Program.cs                 # Avalonia entry point
│   ├── App.axaml(.cs)            # Avalonia Application
│   ├── Platform/                  # NEW: Linux platform abstraction
│   │   ├── IPlatformService.cs
│   │   ├── LinuxPlatformService.cs
│   │   ├── SteamLocator.cs       # Linux Steam detection
│   │   ├── ProtocolRegistrar.cs  # XDG protocol handler
│   │   └── SecretStore.cs        # Linux keyring / file-based
│   ├── Models/                    # Keep as-is (platform-neutral)
│   ├── ViewModels/                # Port: Dispatcher → Avalonia Dispatcher
│   ├── Views/                     # Rewrite: WPF XAML → Avalonia AXAML
│   ├── Services/                  # Port: remove Windows-specific code
│   │   ├── SteamService.cs        # Linux paths, xdg-open
│   │   ├── ProtocolService.cs     # XDG desktop file
│   │   ├── LuaInstaller.cs        # Minor fixes (ctime)
│   │   ├── UnlockerService.cs     # LD_PRELOAD .so injection
│   │   ├── PluginInstallerService.cs  # Linux plugin loader
│   │   ├── HttpServerService.cs   # Remove netsh, WPF dispatcher
│   │   └── ...                    # Other services: mostly portable
│   ├── Resources/                 # Keep all 30 locale .resx files
│   └── Assets/                    # Icons, fonts for Avalonia
├── tests/LuaToolsGui.Tests/       # Port TFM to net8.0
├── scripts/
├── SPEC.md
├── README.md                      # Update for Linux
└── .github/workflows/             # Update CI for Linux
```

## Code Style

- Follow existing C# conventions from the original codebase
- Primary constructors where already used
- `nullable enable`, `ImplicitUsings enable`
- Avalonia XAML uses `.axaml` extension
- Platform-specific code lives in `Platform/` with interfaces

## Testing Strategy

- **Framework**: xunit (keep existing)
- **Location**: `tests/LuaToolsGui.Tests/`
- **Approach**: Port existing 15 test files; change TFM from `net8.0-windows` to `net8.0`; remove WPF references; tests are mostly pure logic (VDF parsing, lua editing, file hashing) so they port cleanly

## Boundaries

- **Always**: Run `dotnet build` before committing; follow existing naming; keep all 29 language .resx files
- **Ask first**: Removing a service entirely (vs stubbing); changing external API contracts
- **Never**: Commit secrets/API keys; remove tests; change the Lua/VDF file format handling

## Success Criteria

1. `dotnet build` succeeds on Linux with `net8.0` TFM
2. App launches, shows Avalonia window with navigation
3. Steam auto-detected on Linux (`~/.local/share/Steam` or `~/.steam/steam`)
4. Lua install/uninstall works for stplug-in
5. Depot manifest management works
6. Settings persist to `~/.config/LuaToolsGui/`
7. All 15 views render in Avalonia
8. Protocol handler registered via XDG
9. System tray works on KDE/GNOME
10. Existing tests pass on Linux

## Open Questions

- **OST/BST modes on Linux**: These are Windows DLL proxy tools. On Linux, the equivalent would be LD_PRELOAD `.so` injection, but OST/BST don't ship Linux binaries. Stub as "Coming soon" or attempt `.so` port? → For now: stub with explanation, keep the mode selector but disable install.
- **Plugin CDP on Linux**: Steam on Linux may not enable CDP by default. Need to verify if `.cef-enable-remote-debugging` works on Linux Steam. → Implement but make graceful fallback if CDP unavailable.
- **Velopack replacement**: No cross-platform auto-updater. → Self-update via GithubProxy releases, or package as AppImage/Flatpak later.
- **DPAPI replacement**: Use `Linux.Security` keyring if available, otherwise file-based with user warning. → File-based for now.
