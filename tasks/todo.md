# LuaTools-linux Task Breakdown

## Phase 1: Foundation

- [ ] 1.1 Convert csproj to cross-platform (net8.0, Avalonia packages, remove WPF/WinForms/Velopack)
- [ ] 1.2 Create Platform abstraction layer (IPlatformService, LinuxPlatformService, SteamLocator, ProtocolRegistrar)
- [ ] 1.3 Create Avalonia App.axaml + Program.cs entry point (replaces WPF App.xaml)
- [ ] 1.4 Create MainWindow.ax Avalonia shell (nav rail, tray, theming)

## Phase 2: Core Services Port

- [ ] 2.1 Port SteamService.cs (Linux Steam detection, xdg-open, process management)
- [ ] 2.2 Port ProtocolService.cs (XDG desktop file instead of registry)
- [ ] 2.3 Port SettingsService.cs (XDG paths, remove StartWithWindows registry)
- [ ] 2.4 Port CacheService.cs (minimal changes, paths already work)
- [ ] 2.5 Port LuaInstaller.cs (fix SetCreationTime for Linux)
- [ ] 2.6 Port LuaVault.cs, LuaEditor/LuaFileParser (mostly platform-neutral)
- [ ] 2.7 Port SteamLibraryService.cs (Linux VDF paths, case-sensitive comparison)
- [ ] 2.8 Port SteamAppListCache, SteamAppInfoCache, SteamDepotInfo, CoverCache
- [ ] 2.9 Port ManifestFile.cs, AppInfoFile/BinaryVdf (platform-neutral codecs)

## Phase 3: Download Engine

- [ ] 3.1 Port DownloadQueue, DownloadItem, DownloadJob, DownloadHistory
- [ ] 3.2 Port ManifestJobFactory (zip apply/revert logic)
- [ ] 3.3 Port HttpFileDownloader, ByteFormat
- [ ] 3.4 Port DepotDownloaderService (runs DepotDownloaderMod — needs .NET on Linux)
- [ ] 3.5 Port SteamlessService, SteamAutoCrackService (Windows-only tools: stub or Wine)
- [ ] 3.6 Port GithubProxy, ProxiedFileDownloader

## Phase 4: Unlocker Modes

- [ ] 4.1 Port UnlockerService — mode detection, GitHub API, asset download
- [ ] 4.2 Stub OST/BST install on Linux (DLL proxy = Windows-only, show "not available" message)
- [ ] 4.3 Port CloudRedirectService (stub if Windows-only)

## Phase 5: Plugin & CDP

- [ ] 5.1 Port PluginInstallerService (Linux: symlink instead of junction, no winmm.dll)
- [ ] 5.2 Port CefInjectorService (CDP injection should work if Steam enables it)
- [ ] 5.3 Port HttpServerService (remove netsh, WPF dispatcher → Avalonia)
- [ ] 5.4 Port PluginAddService, PluginLog

## Phase 6: Views (Avalonia XAML Rewrite)

- [ ] 6.1 MainWindow (nav rail + content host)
- [ ] 6.2 HomeView (dashboard, library cards, status tiles)
- [ ] 6.3 DownloadView (search, source selection, install)
- [ ] 6.4 DownloadsView (queue list, progress)
- [ ] 6.5 ManageView (installed list, flyout actions)
- [ ] 6.6 BuildsView (variant management)
- [ ] 6.7 FixesView (Denuvo fix management)
- [ ] 6.8 ModeView (OST/BST/Custom selector)
- [ ] 6.9 SettingsView (language, tray, donate, auth)
- [ ] 6.10 PluginView (install/uninstall status)
- [ ] 6.11 OnboardingView (first-run wizard)
- [ ] 6.12 Supporting views (DropZone, ConfirmOverlay, LaunchOptionsDialog)

## Phase 7: ViewModels Port

- [ ] 7.1 Port all 14 ViewModels (Dispatcher.Invoke → Avalonia Dispatcher)
- [ ] 7.2 Port PagedList, ToastService

## Phase 8: Auth, Analytics & Backend

- [ ] 8.1 Port AuthService (Linux secret store instead of DPAPI)
- [ ] 8.2 Port LuaToolsApiClient, HubcapService, DonateKeysService
- [ ] 8.3 Port AnalyticsService, HardwareAppIdService
- [ ] 8.4 Port DepotCacheMigrationService, AppliedFixIndexService

## Phase 9: Tests & CI

- [ ] 9.1 Update test csproj (net8.0, remove WPF refs)
- [ ] 9.2 Fix any test compilation errors
- [ ] 9.3 Run tests, verify pass
- [ ] 9.4 Update CI workflow for Linux

## Phase 10: Polish & Publish

- [ ] 10.1 Update README.md for Linux
- [ ] 10.2 Update .gitignore for Avalonia
- [ ] 10.3 Test on Arch Linux with KDE
- [ ] 10.4 Commit and push to GitHub
