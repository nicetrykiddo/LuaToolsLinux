using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;
using System.Runtime.InteropServices;
using LuaToolsGui.Platform;
using LuaToolsGui.Services.Downloads;
using Microsoft.Extensions.Logging.Abstractions;

namespace LuaToolsGui.Services;

internal static class StandaloneOverlay
{
    private const string StoreOrigin = "https://store.steampowered.com";
    private const string LibraryOrigin = "https://steamloopback.host";
    private const string LibraryRoutePrefix = LibraryOrigin + "/routes/library/";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(2) };

    internal sealed record DepotState(long DepotId, string? InstalledManifest, string? LuaManifest,
        string LuaState, string? CacheManifest, string? CacheState, bool HasLegacyCopy = false)
    {
        public bool HasVersionMismatch => LuaState == "Pinned" && InstalledManifest is not null &&
            LuaManifest is not null && LuaManifest != InstalledManifest;
    }
    internal sealed record FixState(string Id, string AppliedAt, int FileCount);
    internal sealed record BuildState(string Hash, string Label, string? BuildId, bool Active, bool Pinned);

    internal sealed record GameState(long AppId, string Name, bool SteamFilesPresent,
        string? LuaFile, bool LuaParsed, DepotState[] Depots, FixState[] Fixes,
        string SteamInstallState, long BytesDownloaded, long BytesToDownload,
        string? ManifestFetchStatus = null, bool ManifestFetchRunning = false, BuildState[]? SavedBuilds = null,
        string? SteamInstallWarning = null)
    {
        public bool CanFetchManifests => Depots.Any(depot => OverlayManifestFetch.NeedsFetch(this, depot));
        public bool LuaImported => LuaFile is not null;
        public bool HasVersionMismatch => SteamInstallState == "Installed" &&
            Depots.Any(depot => depot.HasVersionMismatch);
        public int PinnedManifests => Depots.Count(depot => depot.LuaState == "Pinned");
        public int ValidPinnedManifests => Depots.Count(depot =>
            depot.LuaState == "Pinned" && depot.CacheState == "Valid");
    }

    internal sealed class GameDetailCache
    {
        private static readonly TimeSpan BackgroundRefresh = TimeSpan.FromSeconds(10);
        private readonly Dictionary<long, CachedDetails> _details = [];
        private sealed record CachedDetails(string? InstallDir, bool LuaImported, DateTimeOffset Expires,
            FixState[] Fixes, BuildState[] Builds);

        internal (FixState[] Fixes, BuildState[] Builds) Read(long appId, bool visible,
            bool luaImported, SteamLibraryService.TrackedGame? game, LuaVault? vault, DateTimeOffset now)
        {
            string? installDir = game is { FilesPresent: true } ? game.InstallDir : null;
            if (visible || !_details.TryGetValue(appId, out var data) || now >= data.Expires ||
                data.InstallDir != installDir || data.LuaImported != luaImported)
            {
                data = new CachedDetails(installDir, luaImported, now + BackgroundRefresh,
                    ReadFixes(game), ReadBuilds(vault, appId));
                _details[appId] = data;
            }
            return (data.Fixes, data.Builds);
        }

        internal void RemoveMissing(HashSet<long> appIds)
        {
            foreach (long id in _details.Keys.Where(id => !appIds.Contains(id)).ToArray())
                _details.Remove(id);
        }
    }

    internal static GameState[] ReadGames(SteamService steam, SteamLibraryService library,
        LuaVault? vault = null, GameDetailCache? details = null, IReadOnlySet<long>? visibleApps = null)
    {
        var installed = library.EnumerateTracked()
            .GroupBy(game => game.AppId)
            .Select(group => group.OrderByDescending(game => game.State).First())
            .ToDictionary(g => g.AppId);
        var managed = new Dictionary<long, string>();
        if (steam.StPlugInDir is { } luaDir)
        {
            try
            {
                foreach (var (appId, path) in LuaInstaller.EnumerateInstalled(luaDir))
                    managed[appId] = path;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        var appIds = installed.Keys.Union(managed.Keys).Union(vault?.AppsWithVariants() ?? []).ToHashSet();
        details?.RemoveMissing(appIds);
        var scanTime = DateTimeOffset.UtcNow;
        return appIds.Select(appId =>
        {
            installed.TryGetValue(appId, out var game);
            managed.TryGetValue(appId, out string? luaPath);
            var lua = luaPath is null ? null : LuaFileParser.Parse(luaPath, appId);
            var (fixes, builds) = details is null
                ? (ReadFixes(game), ReadBuilds(vault, appId))
                : details.Read(appId, visibleApps?.Contains(appId) == true, luaPath is not null, game, vault, scanTime);
            return new GameState(appId, game?.Name ?? appId.ToString(), game?.FilesPresent == true,
                Path.GetFileName(luaPath), lua is not null,
                ReadDepots(game?.InstalledDepots, lua, steam.DepotCacheDir, steam.LegacyDepotCacheDir), fixes,
                (game?.State ?? SteamLibraryService.InstallState.NotStarted).ToString(),
                game?.BytesDownloaded ?? 0, game?.BytesToDownload ?? 0,
                SavedBuilds: builds,
                SteamInstallWarning: luaPath is not null && visibleApps?.Contains(appId) == true
                    ? SteamContentHealth.Diagnose(steam.EffectivePath, appId) : null);
        }).OrderByDescending(g => g.LuaImported).ThenBy(g => g.Name).ToArray();
    }

    private static BuildState[] ReadBuilds(LuaVault? vault, long appId)
    {
        if (vault is null) return [];
        try
        {
            var variants = vault.GetVariants(appId);
            if (variants.Count == 0) return [];
            string? active = vault.GetActiveHash(appId);
            return variants.Select(variant => new BuildState(variant.Hash, variant.DisplayLabel, variant.BuildId,
                variant.Hash == active, variant.IsPinned)).ToArray();
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    private static DepotState[] ReadDepots(IReadOnlyDictionary<long, string>? installed, LuaContents? lua,
        string? cache, string? oldCache)
    {
        var declared = new HashSet<long>();
        var disabled = new HashSet<long>();
        if (lua is not null)
        {
            declared.UnionWith(lua.Entries.Where(entry => entry.HasKey).Select(entry => entry.Id));
            disabled.UnionWith(lua.DisabledEntries.Where(entry => entry.HasKey).Select(entry => entry.Id));
        }
        var ids = new HashSet<long>(declared);
        ids.UnionWith(disabled);
        if (installed is not null) ids.UnionWith(installed.Keys);
        if (lua is not null)
        {
            ids.UnionWith(lua.ActivePins.Keys);
            ids.UnionWith(lua.CommentedPins.Keys);
        }

        return ids.Order().Select(id =>
        {
            string? installedManifest = installed?.GetValueOrDefault(id);
            string? pin = lua?.ActivePins.GetValueOrDefault(id);
            string? oldPin = lua?.CommentedPins.GetValueOrDefault(id);
            string state = pin is not null ? "Pinned" : disabled.Contains(id) ? "Disabled" :
                oldPin is not null ? "Unpinned" : declared.Contains(id) ? "Declared" : "None";
            string? manifestToCheck = pin ?? installedManifest ?? oldPin;
            string? availability = null;
            if (manifestToCheck is not null)
            {
                availability = "Missing";
                if (cache is not null)
                {
                    string file = Path.Combine(cache, $"{id}_{manifestToCheck}.manifest");
                    if (File.Exists(file))
                        availability = ManifestFile.Matches(file, id, manifestToCheck) ? "Valid" : "Invalid";
                }
            }
            bool hasLegacyCopy = (availability is "Missing" or "Invalid") && oldCache is not null &&
                ManifestFile.Matches(Path.Combine(oldCache, $"{id}_{manifestToCheck}.manifest"), id, manifestToCheck!);
            return new DepotState(id, installedManifest, pin ?? oldPin, state, manifestToCheck, availability, hasLegacyCopy);
        }).ToArray();
    }

    private static FixState[] ReadFixes(SteamLibraryService.TrackedGame? game)
    {
        if (game is not { FilesPresent: true }) return [];
        var dir = ManifestJobFactory.ResolveInside(game.InstallDir, ManifestJobFactory.FixRecordDir);
        if (dir is null) return [];
        try
        {
            if (!Directory.Exists(dir)) return [];
            return Directory.EnumerateFiles(dir, "*.json")
                .Where(path => ManifestJobFactory.ResolveInside(dir, Path.GetFileName(path)) is not null)
                .Select(ManifestJobFactory.ReadFixRecord)
                .Where(record => record is not null && record.AppId == game.AppId &&
                    record.Files is { Count: > 0 } && !string.IsNullOrWhiteSpace(record.FixId))
                .Select(record => new FixState(record!.FixId, record.AppliedAt, record.Files.Count))
                .OrderByDescending(fix => fix.AppliedAt, StringComparer.Ordinal)
                .ToArray();
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    internal static async Task RunAsync(CancellationToken sessionToken = default)
    {
        using var single = new Mutex(initiallyOwned: false, @"Global\LuaToolsGui.StandaloneOverlay", out bool isFirst);
        if (!isFirst || OverlayAutoStart.IsDisabled()) return;
        string scriptPath = Path.Combine(AppContext.BaseDirectory, "Assets", "store-native.js");
        if (!File.Exists(scriptPath))
        {
            Console.Error.WriteLine("Overlay asset is missing: " + scriptPath);
            return;
        }
        string script = await File.ReadAllTextAsync(scriptPath);
        string libraryPath = Path.Combine(AppContext.BaseDirectory, "Assets", "library-native.js");
        string? libraryScript = File.Exists(libraryPath)
            ? await File.ReadAllTextAsync(libraryPath) : null;
        var settings = new SettingsService();
        AppHttp.ModeProvider = () => settings.DnsMode;
        var steam = new SteamService(settings, new LinuxPlatformService());
        try { OverlaySetup.EnsureBrowserMarker(steam); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { Console.Error.WriteLine("Steam browser setup: " + ex.Message); }
        var library = new SteamLibraryService(steam);
        var vault = new LuaVault(steam);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
        using var termination = OperatingSystem.IsLinux()
            ? PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                context.Cancel = true;
                stop.Cancel();
            })
            : null;
        var backups = steam.EffectivePath is null ? null : LocalSaveBackup.For(steam);
        var backupWatcher = backups == null ? Task.CompletedTask : Task.Run(() => backups.WatchAsync(stop.Token));
        var storeAdds = new OverlayStoreAdd(steam, settings, stop.Token);
        var depotCatalog = new OverlayDepotCatalog(steam, stop.Token);
        var fixCatalog = new OverlayFixCatalog(stop.Token);
        var buildHistory = new OverlayBuildHistory(new SteamBuildHistory(), stop.Token);
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        Console.WriteLine("LuaTools Steam overlay service running. Press Ctrl+C to stop.");

        var connections = new Dictionary<Uri, OverlayConnection>();
        var gameDetails = new GameDetailCache();
        var cache = new CacheService();
        int? cdpPort = null;
        HashSet<long> scannedApps = [];
        GameState[] scannedGames = [];
        long nextGameScan = long.MinValue;
        await using var manifestJobs = new OverlayManifestQueue(
            (game, ct) => OverlayManifestFetch.RunAsync(game, steam, ct), stop.Token);
        Task<string>? signIn = null;
        CancellationTokenSource? signInStop = null;
        bool hadSavedSession = AuthService.HasSavedSession;

        try
        {
            while (!stop.IsCancellationRequested && !OverlayAutoStart.IsDisabled())
            {
                try
                {
                    var current = new HashSet<Uri>();
                    var session = await ReadCdpSessionAsync(cdpPort, Http, FindCandidateCdpPorts, stop.Token);
                    if (cdpPort != session?.Port) nextGameScan = long.MinValue;
                    cdpPort = session?.Port;
                    if (session is { } browser)
                    {
                        using var tabs = browser.Tabs;
                        var visibleApps = ReadVisibleStoreApps(tabs.RootElement);
                        // Poll browser actions and job results quickly without walking the full
                        // Steam library on every poll. Navigation refreshes the newly visible game.
                        void RefreshGames()
                        {
                            settings.Reload();
                            scannedGames = ReadGames(steam, library, vault, gameDetails, visibleApps);
                            scannedApps = visibleApps;
                            nextGameScan = Environment.TickCount64 + 3000;
                        }

                        bool scannedThisPoll = Environment.TickCount64 >= nextGameScan ||
                            !scannedApps.SetEquals(visibleApps);
                        if (scannedThisPoll) RefreshGames();
                        bool hasSavedSession = AuthService.HasSavedSession;
                        if (hasSavedSession && !hadSavedSession)
                            manifestJobs.RetryAfterSignIn();
                        hadSavedSession = hasSavedSession;
                        var games = scannedGames.ToArray();
                        manifestJobs.Advance(games, DateTimeOffset.UtcNow);
                        for (int index = 0; index < games.Length; index++)
                        {
                            var game = games[index];
                            if (manifestJobs.ForGame(game.AppId) is { } job)
                                games[index] = game with
                                {
                                    ManifestFetchRunning = job.Pending,
                                    ManifestFetchStatus = job.Message ?? $"Manifest sync: {job.Label}",
                                };
                        }
                        var storeAddSnapshot = storeAdds.Snapshot();
                        string expression = script.Replace("__LUATOOLS_SETTINGS_JSON__",
                            JsonSerializer.Serialize(new
                            {
                                settings.AutoUpdateApps, settings.DnsMode, settings.FastFetch, settings.DonateKeys,
                                DonationEndpointSecure = DonateKeysService.HasSecureDonationEndpoint,
                                HasSavedSession = hasSavedSession,
                                SignInPending = signIn is { IsCompleted: false },
                                SignInMessage = signIn is { IsCompletedSuccessfully: true } ? signIn.Result : null,
                                ManifestJobs = manifestJobs.Snapshot(),
                                StoreAdds = storeAddSnapshot,
                                DepotCatalog = depotCatalog.Snapshot(),
                                FixCatalog = fixCatalog.Snapshot(),
                                BuildHistory = buildHistory.Snapshot(),
                                DesktopJobs = DesktopQueueSnapshot.Read(),
                                DesktopQueueActive = DesktopQueueSnapshot.IsAlive(),
                                RecentDownloads = cache.GetDownloadHistory()
                                    .Where(record => record.Status == "Completed")
                                    .OrderByDescending(record => record.CompletedAtMs)
                                    .Take(8)
                                    .Select(record => new
                                    {
                                        record.Id, record.AppId, record.Title, record.Kind,
                                        record.CompletedAtMs, record.Message,
                                        CanImportToSteam = record.Kind == nameof(DownloadKind.Depot) &&
                                            record.AppId > 0 &&
                                            DepotDownloaderService.HasDownloadedContent(record.RevealPath)
                                    }).ToArray(),
                            }),
                            StringComparison.Ordinal)
                            .Replace("__LUATOOLS_GAMES_JSON__", JsonSerializer.Serialize(games),
                                StringComparison.Ordinal);
                        foreach (var tab in tabs.RootElement.EnumerateArray())
                        {
                            if (!tab.TryGetProperty("url", out var url)) continue;
                            bool storePage = url.GetString().StartsWithStoreOrigin();
                            bool libraryPage = libraryScript is not null &&
                                (IsLibraryRoute(url.GetString()) || IsLibraryShellPage(url.GetString()) ||
                                 IsLibraryShellTarget(tab)) &&
                                (!tab.TryGetProperty("type", out var type) ||
                                 type.GetString() == "page");
                            if ((!storePage && !libraryPage) ||
                                !tab.TryGetProperty("webSocketDebuggerUrl", out var socket) ||
                                !TryGetLocalSocket(socket.GetString(), browser.Port, out var uri) || uri is null)
                                continue;
                            if (!current.Add(uri)) continue;
                            if (!connections.TryGetValue(uri, out var connection))
                            {
                                connection = new OverlayConnection();
                                connections.Add(uri, connection);
                            }

                            // A previous release may have left controls in a live Steam window.
                            if (libraryPage && connection.LibraryCleaned) continue;
                            OverlayRequest? action;
                            try
                            {
                                action = await connection.UpdateAsync(uri,
                                    libraryPage ? libraryScript! : expression,
                                    libraryPage ? LibraryOrigin : StoreOrigin, stop.Token);
                            }
                            catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
                            catch (Exception ex)
                            {
                                connections.Remove(uri);
                                connection.Dispose();
                                Console.Error.WriteLine("Overlay tab: " + ex.Message);
                                continue;
                            }
                            if (action is null) continue;
                            if (action.Action == "backup-local")
                            {
                                string message;
                                try
                                {
                                    if (backups == null) throw new IOException("Steam folder not found.");
                                    var path = await backups.WriteAsync((uint)action.AppId, stop.Token);
                                    message = "Local backup saved to " + path;
                                }
                                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                                { message = ex.Message; }
                                await connection.ShowStatusAsync(message, stop.Token, action);
                                await connection.FinishNavigationAsync(action.Action, action.AppId, stop.Token);
                                continue;
                            }
                            if (action is { Action: "import-file" or "replace-lua" or "remove-luatools" or
                                "switch-build" or "save-preset" or "rename-build" or
                                "delete-build" or "edit-depot" or "desktop-queue-fix" or "revert-fix" })
                            {
                                // Keep the original fresh-state checks before commands that change files
                                // or start a job. Refresh the resulting UI state on the next poll.
                                if (!scannedThisPoll || nextGameScan == long.MinValue)
                                {
                                    RefreshGames();
                                    games = scannedGames;
                                    scannedThisPoll = true;
                                }
                                nextGameScan = long.MinValue;
                            }
                            if (action is { Action: "import-file", ImportPath: not null } or
                                { Action: "replace-lua" or "cancel-import" })
                            {
                                try { await HandleImportAsync(action, connection, steam, settings, stop.Token); }
                                catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
                                catch (Exception ex)
                                {
                                    connection.PendingReplacement = null;
                                    await connection.ShowImportStatusAsync("Could not import: " + ex.Message,
                                        action.AppId, stop.Token);
                                }
                                continue;
                            }
                            if (action is { Action: "remove-luatools" } removal)
                            {
                                var selected = games.FirstOrDefault(game => game.AppId == removal.AppId);
                                string result;
                                if (selected is null || (!selected.LuaImported &&
                                    !vault.HasVariants(removal.AppId)))
                                    result = "No LuaTools data found for this app.";
                                else if (storeAdds.ForGame(removal.AppId)?.Busy == true ||
                                    manifestJobs.ForGame(removal.AppId)?.Pending == true)
                                    result = "An import is still active. Cancel or finish it before removing.";
                                else
                                {
                                    try
                                    {
                                        using var held = SharedDownloadLock.TryAcquireApp(removal.AppId);
                                        result = held is null
                                            ? "A LuaTools operation is active. Finish it before removing this game."
                                            : LuaToolsCleanup.Remove(removal.AppId, steam, vault, cache);
                                    }
                                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                        or InvalidDataException)
                                    {
                                        result = "Removal failed: " + ex.Message;
                                    }
                                }
                                await connection.ShowStatusAsync(result, stop.Token, removal);
                                continue;
                            }
                            if (action is { Action: "load-build-history" } historyRequest)
                            {
                                buildHistory.Load(historyRequest.AppId);
                                continue;
                            }
                            if (action is { Action: "desktop-queue-control", ItemId: { } queueItem,
                                Operation: { } queueOperation })
                            {
                                bool sent = DesktopQueueSnapshot.IsAlive() &&
                                    DesktopQueueBridge.Send(new DesktopQueueBridge.Command(
                                        queueOperation, queueItem));
                                await connection.ShowStatusAsync(sent
                                    ? "Sent to desktop download manager."
                                    : "Desktop downloads are not available. Open the desktop app.", stop.Token, action);
                                continue;
                            }
                            if (action is { Action: "lookup-depot-files" } depotLookup)
                            {
                                depotCatalog.Load(depotLookup.AppId);
                                continue;
                            }
                            if (action is { Action: "queue-depot-files" } depotDownload)
                            {
                                string result = await QueueOverlayDepotsAsync(depotDownload, stop.Token);
                                await connection.ShowStatusAsync(result, stop.Token, action);
                                continue;
                            }
                            if (action is { Action: "import-depot-to-steam", ItemId: not null } import)
                            {
                                string result = await QueueOverlaySteamImportAsync(import, stop.Token);
                                await connection.ShowStatusAsync(result, stop.Token, action);
                                continue;
                            }
                            if (action is { Action: "lookup-sources" } lookup)
                            {
                                storeAdds.CheckSources(lookup.AppId);
                                continue;
                            }
                            if (action is { Action: "desktop-queue-fix", FixId: { } selectedFixId,
                                Operation: { } slot } requestFix)
                            {
                                var game = games.FirstOrDefault(item => item.AppId == requestFix.AppId);
                                var available = fixCatalog.Snapshot().FirstOrDefault(
                                    item => item.AppId == requestFix.AppId && item.Phase == "ready");
                                var listed = available?.Fixes.FirstOrDefault(item => item.Id == selectedFixId &&
                                    (slot == "fix" ? item.HasFix : slot == "manifest" && item.HasManifest));
                                string status;
                                if (listed is null)
                                    status = "Refresh the fix listing first.";
                                else if (slot == "fix" && game?.SteamInstallState != "Installed")
                                    status = "Finish installing the game before applying a fix.";
                                else if (!AuthService.HasSavedSession)
                                    status = "Sign in to LuaTools in the Account tab, then retry.";
                                else
                                {
                                    string filename = (slot == "fix" ? listed.FixFilename :
                                        listed.ManifestFilename) ?? $"{selectedFixId}-{slot}.zip";
                                    if (Path.GetFileName(filename) != filename) filename = "fix-download.zip";
                                    string name = game?.Name ?? requestFix.AppId.ToString();
                                    var command = new DesktopQueueBridge.Command(
                                        "queue-fix", "", AppId: requestFix.AppId, FixId: selectedFixId, Slot: slot,
                                        GameName: name[..Math.Min(200, name.Length)],
                                        FixTitle: listed.Title[..Math.Min(200, listed.Title.Length)],
                                        FileName: filename[..Math.Min(200, filename.Length)]);
                                    status = await QueueOnlineFixAsync(command, stop.Token);
                                }
                                await connection.ShowStatusAsync(status, stop.Token, requestFix);
                                continue;
                            }
                            if (action is { Action: "lookup-fixes" } fixLookup)
                            {
                                fixCatalog.Check(fixLookup.AppId);
                                continue;
                            }
                            if (action is { Action: "download-from-source", SourceName: { } sourceName } source)
                            {
                                if (!storeAdds.StartDownload(source.AppId, sourceName))
                                    await connection.ShowStatusAsync(
                                        "Import request was not accepted. Refresh the source list and try again.", stop.Token, source);
                                continue;
                            }
                            if (action is { Action: "generate-dlc" } generate)
                            {
                                if (!storeAdds.GenerateDlc(generate.AppId))
                                    await connection.ShowStatusAsync(
                                        "A metadata operation is already running for this game.", stop.Token, generate);
                                continue;
                            }
                            if (action is { Action: "cancel-import-download" } cancelDownload)
                            {
                                if (!storeAdds.Cancel(cancelDownload.AppId))
                                    await connection.ShowStatusAsync("This download is no longer cancellable.", stop.Token, cancelDownload);
                                continue;
                            }
                            if (action is { Action: "fetch-manifests" } fetch)
                            {
                                var game = games.FirstOrDefault(candidate => candidate.AppId == fetch.AppId);
                                if (game is not null && manifestJobs.Enqueue(game))
                                    manifestJobs.Advance(games, DateTimeOffset.UtcNow);
                                else
                                    await connection.ShowStatusAsync("Manifest sync has changed. Check Downloads for the current status.", stop.Token, action);
                                continue;
                            }
                            if (action is { Action: "pause-manifests" or "resume-manifests" or
                                "cancel-manifests" or "remove-manifests" } control)
                            {
                                if (manifestJobs.Control(control.AppId, control.Action))
                                    manifestJobs.Advance(games, DateTimeOffset.UtcNow);
                                else
                                    await connection.ShowStatusAsync("Manifest sync has changed. Check Downloads for the current status.", stop.Token, action);
                                continue;
                            }
                            if (action is { Action: "set-overlay-setting", Setting: { } option, SettingValue: { } value })
                            {
                                bool saved = SaveOverlaySetting(settings, option, value);
                                await connection.ShowStatusAsync(saved
                                    ? "Saved. Steam and the desktop app share these settings."
                                    : "Could not save that setting.", stop.Token, action,
                                    saved ? settings : null);
                                continue;
                            }
                            if (action is { Action: "sign-in" })
                            {
                                if (signIn is null || signIn.IsCompleted)
                                {
                                    signInStop?.Dispose();
                                    signInStop = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                                    signIn = SignInAsync(signInStop.Token);
                                }
                                continue;
                            }
                            if (action is { Action: "cancel-sign-in" })
                            {
                                if (signIn is { IsCompleted: false }) signInStop?.Cancel();
                                continue;
                            }
                            if (action is { Action: "switch-build", BuildHash: { } buildHash } build)
                            {
                                using var gate = SharedDownloadLock.TryAcquireApp(build.AppId);
                                string status;
                                if (gate is null)
                                    status = "A LuaTools operation is active. Finish it before switching builds.";
                                else
                                {
                                    var variant = vault.GetVariants(build.AppId).FirstOrDefault(saved => saved.Hash == buildHash);
                                    status = variant is not null && vault.Apply(build.AppId, variant)
                                        ? "Saved version selected. Check Depots to see which version Steam has installed."
                                        : "Could not switch to that saved build. The Lua file or build may have changed.";
                                }
                                await connection.ShowStatusAsync(status, stop.Token, action);
                                continue;
                            }
                            if (action is { Action: "save-preset" or "rename-build" or "delete-build" or
                                "edit-depot" } editing)
                            {
                                string status;
                                if (!games.Any(game => game.AppId == editing.AppId && game.LuaImported))
                                    status = "Import a Lua file first.";
                                else
                                {
                                    using var gameLock = SharedDownloadLock.TryAcquireApp(editing.AppId);
                                    if (gameLock is null)
                                    {
                                        await connection.ShowStatusAsync(
                                            "A LuaTools operation is active. Finish it before editing this game.", stop.Token, editing);
                                        continue;
                                    }
                                    try
                                    {
                                        status = editing.Action switch
                                        {
                                            "save-preset" => OverlayGameEditing.SavePreset(vault,
                                                editing.AppId, editing.Label ?? ""),
                                            "rename-build" => OverlayGameEditing.RenameBuild(vault,
                                                editing.AppId, editing.BuildHash ?? "", editing.Label ?? ""),
                                            "delete-build" => OverlayGameEditing.DeleteBuild(vault,
                                                editing.AppId, editing.BuildHash ?? ""),
                                            "edit-depot" => OverlayGameEditing.ChangeDepot(vault,
                                                editing.AppId, editing.DepotId, editing.Setting ?? ""),
                                            _ => "Unsupported edit."
                                        };
                                    }
                                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                        or InvalidDataException or ArgumentException)
                                    {
                                        status = "Could not save changes: " + ex.Message;
                                    }
                                }
                                await connection.ShowStatusAsync(status, stop.Token, action);
                                continue;
                            }
                            if (action is { Action: "revert-fix", FixId: { } fixId } revert)
                            {
                                var selected = games.FirstOrDefault(game => game.AppId == revert.AppId);
                                string status = "That local fix record is no longer available.";
                                if (selected is not null && selected.Fixes.Any(fix => fix.Id == fixId))
                                {
                                    var index = new AppliedFixIndexService(library,
                                        NullLogger<AppliedFixIndexService>.Instance);
                                    var result = await Task.Run(() => ManifestJobFactory.RevertRecordedFix(
                                        library, index, selected.AppId, fixId, selected.Name), stop.Token);
                                    status = result.Message ?? (result.Ok ? "Fix reverted." : "Could not revert the fix.");
                                }
                                await connection.ShowStatusAsync(status, stop.Token, revert);
                                continue;
                            }
                            string? steamUri = action.Action == "open-downloads" ? "steam://open/downloads" : null;
                            if (steamUri is null && !TryGetGameActionUri(action.Action, action.AppId, games, out steamUri))
                            {
                                await connection.ShowStatusAsync("This action is no longer available for this game.", stop.Token, action);
                                continue;
                            }
                            try
                            {
                                await OpenGameActionAsync(steamUri!, stop.Token,
                                    forwardToSteam: action.Action == "steam-launch-options");
                            }
                            catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
                            catch (Exception ex)
                            {
                                Console.Error.WriteLine("Steam action: " + ex.Message);
                                await connection.ShowStatusAsync("Steam did not accept that request: " + ex.Message, stop.Token, action);
                            }
                            await connection.FinishNavigationAsync(action.Action, action.AppId, stop.Token);
                        }
                    }
                    foreach (var uri in connections.Keys.Where(uri => !current.Contains(uri)).ToArray())
                    {
                        connections[uri].Dispose();
                        connections.Remove(uri);
                    }
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
                catch (Exception ex) { Console.Error.WriteLine("Overlay scan: " + ex.Message); }
                try { await Task.Delay(cdpPort is null ? 1000 : 500, stop.Token); }
                catch (OperationCanceledException) { break; }
            }
        }
        finally
        {
            stop.Cancel();
            foreach (var connection in connections.Values) connection.Dispose();
            await backupWatcher;
            if (signIn is not null) await signIn;
            signInStop?.Dispose();
        }
    }

    private static async Task<string> SignInAsync(CancellationToken ct)
    {
        try
        {
            var auth = new AuthService();
            await auth.SignInAsync(ct);
            return auth.IsCurrentSessionSaved
                ? "Signed in to lua.tools. You can return to Steam."
                : "Could not save the lua.tools session. Check your configuration folder permissions.";
        }
        catch (Exception) when (ct.IsCancellationRequested) { return "Sign-in cancelled."; }
        catch (Exception) { return "Could not complete lua.tools sign-in. Try again."; }
    }

    internal static async Task<int?> FindCdpPortAsync(CancellationToken ct)
    {
        var session = await ReadCdpSessionAsync(null, Http, FindCandidateCdpPorts, ct);
        session?.Tabs.Dispose();
        return session?.Port;
    }

    internal static async Task<(int Port, JsonDocument Tabs)?> ReadCdpSessionAsync(int? knownPort,
        HttpClient http, Func<IEnumerable<int>> discoverPorts, CancellationToken ct)
    {
        if (knownPort is { } previous && await ReadCdpTabsAsync(http, previous, ct) is { } current)
            return (previous, current);

        foreach (int port in discoverPorts())
        {
            if (port != knownPort && await ReadCdpTabsAsync(http, port, ct) is { } tabs)
                return (port, tabs);
        }
        return null;
    }

    private static List<int> FindCandidateCdpPorts()
    {
        var ports = new List<int>();
        if (OperatingSystem.IsLinux())
        {
            Process[] helpers;
            try { helpers = Process.GetProcessesByName("steamwebhelper"); }
            catch { helpers = []; }
            foreach (var helper in helpers)
            {
                using (helper)
                {
                    try
                    {
                        string command = File.ReadAllText($"/proc/{helper.Id}/cmdline");
                        foreach (int discovered in ParseCdpPorts(command))
                            if (!ports.Contains(discovered) && ports.Count < 24)
                                ports.Add(discovered);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }
        }
        if (!ports.Contains(8080)) ports.Add(8080);
        // Steam Deck's CEF debugging option commonly exposes port 8081.
        if (!ports.Contains(8081)) ports.Add(8081);
        return ports;
    }

    private static async Task<JsonDocument?> ReadCdpTabsAsync(HttpClient http, int port, CancellationToken ct)
    {
        try
        {
            var tabs = JsonDocument.Parse(await http.GetStringAsync(
                $"http://127.0.0.1:{port}/json/list", ct));
            if (tabs.RootElement.ValueKind == JsonValueKind.Array) return tabs;
            tabs.Dispose();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is HttpRequestException or JsonException or OperationCanceledException) { }
        return null;
    }

    internal static int[] ParseCdpPorts(string commandLine) =>
        commandLine.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(arg => arg.StartsWith("--remote-debugging-port=", StringComparison.Ordinal))
            .Select(arg => arg["--remote-debugging-port=".Length..])
            .Select(arg => int.TryParse(arg, out int port) && port is >= 1024 and <= 65535 ? port : 0)
            .Where(port => port != 0).Distinct().Take(8).ToArray();

    private static bool TryGetLocalSocket(string? address, int port, out Uri? uri) =>
        Uri.TryCreate(address, UriKind.Absolute, out uri) &&
        uri.Scheme == "ws" && uri.IsLoopback && uri.Port == port && uri.UserInfo.Length == 0 &&
        uri.AbsolutePath.StartsWith("/devtools/page/", StringComparison.Ordinal);

    private static LuaInstaller CreateInstaller(SteamService steam, SettingsService settings) =>
        new(steam, settings, new CacheService(), new LuaVault(steam));

    private static async Task HandleImportAsync(OverlayRequest request, OverlayConnection connection,
        SteamService steam, SettingsService settings, CancellationToken ct)
    {
        var pending = connection.PendingReplacement;
        connection.PendingReplacement = null;
        if (request.Action == "cancel-import")
        {
            await connection.ShowImportStatusAsync("Import canceled.", request.AppId, ct);
            return;
        }
        if (request.Action == "replace-lua")
        {
            string status = "Select the Lua file again.";
            if (pending is not null && pending.Value.Page == request.AppId)
            {
                var review = pending.Value.Review;
                using var gate = SharedDownloadLock.TryAcquireApp(review.Preview.AppId);
                status = gate is null
                    ? "A LuaTools operation is active. Select the file again when it finishes."
                    : OverlayLuaReplacement.Apply(review, CreateInstaller(steam, settings),
                        Path.Combine(AppPaths.DataDir, "lua-backups"));
            }
            await connection.ShowImportStatusAsync(status, request.AppId, ct);
            return;
        }
        string path = request.ImportPath!;
        string extension = Path.GetExtension(path);
        long? selectedApp = extension.Equals(".zip", StringComparison.OrdinalIgnoreCase)
            ? LuaInstaller.AppIdForZip(path)
            : extension.Equals(".lua", StringComparison.OrdinalIgnoreCase) ? LuaInstaller.AppIdFromFileName(path) : null;
        if (selectedApp is long appId && appId is > 0 and <= uint.MaxValue && steam.StPlugInDir is string plugDir)
        {
            string installed = Path.Combine(plugDir, $"{appId}.lua");
            if (File.Exists(installed))
            {
                OverlayLuaReplacement.Pending? replacement;
                bool manifestOnly = false;
                try
                {
                    replacement = OverlayLuaReplacement.Prepare(path, installed, appId, settings.AutoUpdateApps,
                        out manifestOnly);
                }
                catch (InvalidDataException) { replacement = null; }
                catch (IOException) { replacement = null; }
                catch (UnauthorizedAccessException) { replacement = null; }
                if (manifestOnly)
                {
                    await connection.ShowImportStatusAsync(ImportLocalFile(path, steam, settings), request.AppId, ct);
                    return;
                }
                if (replacement is not null) connection.PendingReplacement = (request.AppId, replacement);
                await connection.ShowImportStatusAsync(
                    replacement is null ? "Could not compare the Lua files. Check the App ID and file permissions." :
                        $"Review the Lua changes for App ID {appId}.",
                    request.AppId, ct, replacement?.Preview);
                return;
            }
        }

        await connection.ShowImportStatusAsync(ImportLocalFile(path, steam, settings), request.AppId, ct);
    }

    internal static string ImportLocalFile(string path, SteamService steam, SettingsService settings)
    {
        if (string.Equals(Path.GetExtension(path), ".manifest", StringComparison.OrdinalIgnoreCase))
        {
            var result = LuaInstaller.InstallManifestFile(path, steam.DepotCacheDir);
            return result.AnyFailed
                ? "Could not import. Choose a readable depot_manifest.manifest with matching IDs."
                : "Manifest imported into the Steam cache.";
        }

        bool archive = string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase);
        if (!archive && !string.Equals(Path.GetExtension(path), ".lua", StringComparison.OrdinalIgnoreCase))
            return "Choose a Lua file, depot manifest, or ZIP bundle.";
        long? namedId = archive ? LuaInstaller.AppIdForZip(path) : LuaInstaller.AppIdFromFileName(path);
        if (namedId is not long appId || appId is <= 0 or > uint.MaxValue)
            return archive ? "The bundle needs an App ID in its ZIP or Lua filename."
                : "Choose a .lua file named with its Steam App ID, a depot manifest, or a ZIP bundle.";

        using var gate = SharedDownloadLock.TryAcquireApp(appId);
        if (gate is null) return "A LuaTools operation is active. Try the import again when it finishes.";

        var installer = CreateInstaller(steam, settings);
        if (!archive && installer.ReadInstalledLua(appId) is not null)
            return $"Lua already exists for App ID {appId}. Use the desktop app to review and replace it.";

        InstallResult added;
        try
        {
            added = archive
                ? installer.InstallZip(path, appId, source: "Steam overlay", allowLuaOverwrite: false)
                : installer.InstallLua(path, appId, source: "Steam overlay", allowOverwrite: false);
        }
        catch (IOException) { return "Could not read the ZIP bundle."; }
        catch (InvalidDataException) { return "Could not read the ZIP bundle."; }
        catch (UnauthorizedAccessException) { return "Could not access the selected file or Steam folder."; }
        if (archive)
        {
            if (added.Error == $"Lua already exists for App ID {appId}.")
                return $"Lua already exists for App ID {appId}. Use the desktop app to review and replace it.";
            if (added.AnyFailed)
                return added.LuaInstalled || added.ManifestCount > 0
                    ? $"Bundle partially imported for App ID {appId}. Review the game's files before retrying."
                    : "Could not import the bundle. Check its App ID, manifest IDs, and Steam folder permissions.";
            if (!added.LuaInstalled && added.ManifestCount == 0)
                return "The ZIP bundle has no Lua file or depot manifests.";
            return $"Bundle imported for App ID {appId}. Files copied to the Steam folder.";
        }

        if (added.LuaInstalled)
            return added.AnyFailed
                ? $"Lua imported for App ID {appId}. Open the desktop app to check Steam integration."
                : $"Lua imported for App ID {appId}. Check Steam after restarting the client.";
        return "Could not import. Make sure the Lua file declares its App ID and the Steam folder is writable.";
    }

    internal static bool SaveOverlaySetting(SettingsService settings, string option, string value)
    {
        try
        {
            switch (option)
            {
                case "auto-update" when bool.TryParse(value, out bool update):
                    settings.AutoUpdateApps = update;
                    return true;
                case "dns" when value is "Auto" or "Always" or "Never":
                    settings.DnsMode = value;
                    return true;
                case "fast-fetch" when bool.TryParse(value, out bool fast):
                    settings.FastFetch = fast;
                    return true;
                case "donate-keys" when bool.TryParse(value, out bool donate):
                    settings.DonateKeys = donate;
                    return true;
                default:
                    return false;
            }
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal sealed record OverlayRequest(string Action, long AppId, string? ImportPath = null,
        string? FixId = null, string? BuildHash = null, string? Setting = null, string? SettingValue = null,
        string? SourceName = null, string? Label = null, long DepotId = 0, string? ItemId = null, string? Operation = null,
        long[]? DepotIds = null)
    {
        // Match requestKey in store-native.js so a reply unlocks only the originating control.
        internal string StatusKey => Action switch
        {
            "edit-depot" => $"{Action}:{DepotId}:{Setting}",
            "set-overlay-setting" => $"{Action}:{Setting}",
            "switch-build" => $"{Action}:{BuildHash}",
            "desktop-queue-control" => $"{Action}:{ItemId}:{Operation}",
            "desktop-queue-fix" => $"{Action}:{FixId}:{Operation}",
            _ => Action
        };
    }

    internal static bool TryGetGameActionUri(string action, long id, IReadOnlyList<GameState> games, out string? uri)
    {
        uri = null;
        if (id is <= 0 or > uint.MaxValue) return false;
        var game = games.FirstOrDefault(game => game.AppId == id);
        // Global desktop navigation does not require a locally tracked game.
        if (game is null && action is not ("desktop-downloads" or "desktop-settings" or
            "desktop-mode" or "desktop-plugin" or "workshop" or "fixes" or "desktop-saves")) return false;
        uri = action switch
        {
            "library" => NativeSteamOperations.Url(NativeSteamOperations.Operation.OpenLibrary, id),
            "steam-launch-options" when game?.SteamInstallState == "Installed" =>
                NativeSteamOperations.Url(NativeSteamOperations.Operation.OpenGameProperties, id),
            "workshop" => $"https://steamcommunity.com/app/{id}/workshop/",
            "fixes" => $"luatools://fix/{id}",
            "desktop-add" => $"luatools://add/{id}",
            "desktop-builds" => $"luatools://builds/{id}",
            "desktop-depot-download" when game?.LuaImported == true =>
                $"luatools://depot-download/{id}",
            "desktop-downloads" => $"luatools://downloads/{id}",
            "desktop-settings" => $"luatools://settings/{id}",
            "desktop-saves" => $"luatools://saves/{id}",
            "desktop-mode" => $"luatools://mode/{id}",
            "desktop-plugin" => $"luatools://plugin/{id}",
            "desktop-launch-options" => $"luatools://launch-options/{id}",
            "play" when game?.SteamInstallState == "Installed" => $"steam://rungameid/{id}",
            _ => null,
        };
        return uri is not null;
    }

    internal static ProcessStartInfo BackgroundWorkerLaunchInfo(string executable, bool independent)
    {
        // An overlay instance runs inside luatools-steam-session.service.
        // Closing Steam can terminate that service's ENTIRE cgroup, including
        // ordinary child processes. A file transfer that shuts down Steam must
        // instead run in its own transient user scope.
        var start = new ProcessStartInfo(independent ? "systemd-run" : executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = false,
            RedirectStandardError = false,
        };
        if (independent)
        {
            start.ArgumentList.Add("--user");
            start.ArgumentList.Add("--scope");
            start.ArgumentList.Add("--collect");
            start.ArgumentList.Add("--quiet");
            start.ArgumentList.Add(executable);
        }
        start.ArgumentList.Add("--minimized");
        return start;
    }

    private static async Task<bool> EnsureBackgroundWorkerAsync(CancellationToken ct,
        bool independent = false)
    {
        if (DesktopQueueSnapshot.IsAlive()) return true;
        if (independent && !OperatingSystem.IsLinux()) return false;
        try
        {
            string? executable = Environment.ProcessPath;
            if (executable is null || !File.Exists(executable)) return false;
            using var child = Process.Start(BackgroundWorkerLaunchInfo(executable, independent));
            if (child is null) return false;
            // Scope launch inherits the graphical session's environment and
            // moves its worker into a separate cgroup before signaling readiness.
            for (int i = 0; i < 50 && !ct.IsCancellationRequested; i++)
            {
                if (DesktopQueueSnapshot.IsAlive()) return true;
                if (child.HasExited && child.ExitCode != 0) return false;
                await Task.Delay(200, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            System.ComponentModel.Win32Exception or InvalidOperationException)
        { Console.Error.WriteLine("Could not start background download worker: " + ex.Message); }
        return DesktopQueueSnapshot.IsAlive();
    }

    private static async Task<string> QueueOverlaySteamImportAsync(OverlayRequest request, CancellationToken ct)
    {
        if (request.ItemId is not { Length: 32 } id || !id.All(Uri.IsHexDigit))
            return "Invalid completed download selection.";
        if (!DesktopQueueSnapshot.IsAlive() && !await EnsureBackgroundWorkerAsync(ct, independent: true))
            return "The independent transfer worker could not start. Start LuaTools minimized outside the Steam session, then retry.";
        var command = new DesktopQueueBridge.Command("import-depot", id, AppId: request.AppId);
        return await DesktopQueueBridge.SendFixAsync(command, ct) switch
        {
            DesktopQueueBridge.FixDispatch.Queued =>
                "Steam transfer accepted. The worker will close Steam, move only missing files, and restart it. Steam must still verify the files.",
            DesktopQueueBridge.FixDispatch.AlreadyQueued =>
                "A Steam transfer is already running.",
            DesktopQueueBridge.FixDispatch.Unconfirmed =>
                "Transfer not acknowledged. Check downloaded files before retrying.",
            _ => "Steam transfer rejected. The game must have an incomplete Steam install location, and no downloads may be active. Check the Downloads status."
        };
    }

    private static async Task<string> QueueOverlayDepotsAsync(OverlayRequest request, CancellationToken ct)
    {
        if (request.AppId is <= 0 or > uint.MaxValue ||
            request.DepotIds is not { Length: >= 1 and <= 32 })
            return "Select at least one valid depot.";
        if (!DesktopQueueSnapshot.IsAlive() && !await EnsureBackgroundWorkerAsync(ct, independent: true))
            return "The independent download worker could not start. Check the user systemd session or start LuaTools minimized.";
        var command = new DesktopQueueBridge.Command("queue-depot", "",
            AppId: request.AppId, DepotIds: request.DepotIds);
        return await DesktopQueueBridge.SendFixAsync(command, ct) switch
        {
            DesktopQueueBridge.FixDispatch.Queued =>
                "Depot download queued. Follow progress in the Steam LuaTools Downloads tab.",
            DesktopQueueBridge.FixDispatch.AlreadyQueued =>
                "This game already has an active depot download.",
            DesktopQueueBridge.FixDispatch.Unconfirmed =>
                "Download worker did not acknowledge this request. Check Downloads before retrying.",
            _ => "Could not queue selected depots. Check that their keys and manifests are available.",
        };
    }

    private static async Task<string> QueueOnlineFixAsync(DesktopQueueBridge.Command command,
        CancellationToken ct)
    {
        try
        {
            bool startingDesktop = !DesktopQueueSnapshot.IsAlive();
            if (startingDesktop)
                await OpenGameActionAsync($"luatools://fix/{command.AppId}", ct);

            TimeSpan? receiptTimeout = startingDesktop ? TimeSpan.FromSeconds(5) : null;
            return await DesktopQueueBridge.SendFixAsync(command, ct, timeout: receiptTimeout) switch
            {
                DesktopQueueBridge.FixDispatch.Queued => "Fix queued. Follow its progress in Downloads.",
                DesktopQueueBridge.FixDispatch.AlreadyQueued => "This fix is already in Downloads.",
                DesktopQueueBridge.FixDispatch.Unconfirmed => "The desktop did not confirm the request. Check Downloads before retrying.",
                _ => "The desktop could not queue this fix. Check the selected game and try again.",
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            return "Could not open the desktop download manager: " + ex.Message;
        }
    }

    internal static bool ForwardDesktopLinkToRunningApp(string uri, bool desktopAlive)
    {
        if (!desktopAlive || !Uri.TryCreate(uri, UriKind.Absolute, out var target) ||
            !target.Scheme.Equals("luatools", StringComparison.OrdinalIgnoreCase) ||
            ProtocolService.Parse(uri).Action is null)
            return false;
        // The running desktop's protocol timer consumes this file. Opening the
        // desktop executable again can leave a second instance blocked on the
        // named single-instance mutex, rather than ever delivering the request.
        ProtocolService.WritePending(uri);
        ProtocolService.RequestActivation();
        return true;
    }

    internal static async Task OpenGameActionAsync(string uri, CancellationToken ct,
        bool forwardToSteam = false)
    {
        if (!forwardToSteam &&
            ForwardDesktopLinkToRunningApp(uri, DesktopQueueSnapshot.IsAlive()))
            return;

        // The Steam client URI still needs normal Steam forwarding. If the desktop
        // isn't alive, use the registered handler to launch a real first instance.
        string executable = forwardToSteam && File.Exists("/usr/bin/steam")
            ? "/usr/bin/steam" : "/usr/bin/xdg-open";
        var info = new ProcessStartInfo(executable) { UseShellExecute = false };
        info.ArgumentList.Add(uri);
        using var request = Process.Start(info)
            ?? throw new IOException("Could not start the desktop URL handler.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        await request.WaitForExitAsync(timeout.Token);
        if (request.ExitCode != 0)
            throw new IOException($"Desktop URL handler exited with code {request.ExitCode}.");
        Console.WriteLine("Desktop URL handler accepted " + uri);
    }

    private sealed class OverlayConnection : IDisposable
    {
        private readonly ClientWebSocket _socket = new();
        private int _requestId;
        private string? _frameId;
        private int _contextId;
        internal (long Page, OverlayLuaReplacement.Pending Review)? PendingReplacement { get; set; }

        private void ResetContext()
        {
            _frameId = null;
            _contextId = 0;
            PendingReplacement = null;
        }

        private async Task<JsonElement?> EvaluateAsync(string expression, CancellationToken ct,
            bool returnByValue = true)
        {
            try
            {
                return await SendAsync(_socket, ++_requestId, "Runtime.evaluate", new
                {
                    contextId = _contextId,
                    expression,
                    returnByValue
                }, ct);
            }
            catch (IOException ex) when (IsMissingExecutionContext(ex.Message))
            {
                ResetContext();
                return null;
            }
        }

        internal bool LibraryCleaned { get; private set; }

        internal async Task<OverlayRequest?> UpdateAsync(Uri uri, string expression,
            string expectedOrigin, CancellationToken ct)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            if (_socket.State == WebSocketState.None)
                await _socket.ConnectAsync(uri, timeout.Token);

            var tree = await SendAsync(_socket, ++_requestId, "Page.getFrameTree", new { }, timeout.Token);
            var frame = tree.GetProperty("frameTree").GetProperty("frame");
            string? id = frame.GetProperty("id").GetString();
            string? page = frame.GetProperty("url").GetString();
            if (id is null || !(expectedOrigin == LibraryOrigin
                ? IsLibraryRoute(page) || IsLibraryShellPage(page) : page.StartsWithStoreOrigin()))
            {
                ResetContext();
                return null;
            }
            if (_frameId != id || _contextId <= 0)
            {
                ResetContext();
                var world = await SendAsync(_socket, ++_requestId, "Page.createIsolatedWorld",
                    new { frameId = id, worldName = "luatools-standalone" }, timeout.Token);
                _contextId = world.GetProperty("executionContextId").GetInt32();
                _frameId = id;
            }
            var evaluated = await EvaluateAsync(
                $"location.origin === '{expectedOrigin}' ? ({expression}) : null",
                timeout.Token);
            if (evaluated is null) return null;
            var response = evaluated.Value;
            if (response.TryGetProperty("exceptionDetails", out _)) return null;
            if (expectedOrigin == LibraryOrigin)
            {
                LibraryCleaned = true;
                return null;
            }
            if (!response.GetProperty("result").TryGetProperty("value", out var value) ||
                value.ValueKind != JsonValueKind.Object ||
                !value.TryGetProperty("action", out var action) || action.ValueKind != JsonValueKind.String)
                return null;
            if (!value.TryGetProperty("appId", out var appId) || appId.ValueKind != JsonValueKind.Number ||
                !appId.TryGetInt64(out long numericId) || numericId is <= 0 or > uint.MaxValue)
                return null;
            if (action.GetString() == "import-file")
            {
                try
                {
                    string? path = await ReadSelectedFilePathAsync(timeout.Token);
                    if (path is not null) return new OverlayRequest("import-file", numericId, ImportPath: path);
                    await ShowImportStatusAsync("Could not read the selected file.", numericId, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception)
                {
                    await ShowImportStatusAsync("Could not read the selected file.", numericId, ct);
                }
                return null;
            }
            if (action.GetString() == "desktop-queue-fix" &&
                value.TryGetProperty("fixId", out var selectedFix) &&
                selectedFix.ValueKind == JsonValueKind.String &&
                selectedFix.GetString() is { Length: > 0 and <= 128 } selectedFixId &&
                value.TryGetProperty("slot", out var selectedSlot) &&
                selectedSlot.ValueKind == JsonValueKind.String &&
                selectedSlot.GetString() is "manifest" or "fix")
                return new OverlayRequest("desktop-queue-fix", numericId,
                    FixId: selectedFixId, Operation: selectedSlot.GetString());
            if (action.GetString() == "queue-depot-files" &&
                value.TryGetProperty("depotIds", out var depotIdsJson) &&
                depotIdsJson.ValueKind == JsonValueKind.Array &&
                depotIdsJson.GetArrayLength() is >= 1 and <= 32)
            {
                var ids = new List<long>();
                foreach (var depot in depotIdsJson.EnumerateArray())
                {
                    if (depot.ValueKind != JsonValueKind.Number ||
                        !depot.TryGetInt64(out long selectedDepotId) || selectedDepotId is <= 0 or > uint.MaxValue)
                        return null;
                    ids.Add(selectedDepotId);
                }
                if (ids.Distinct().Count() != ids.Count) return null;
                return new OverlayRequest("queue-depot-files", numericId, DepotIds: ids.ToArray());
            }
            if (action.GetString() == "import-depot-to-steam" &&
                value.TryGetProperty("itemId", out var completedId) &&
                completedId.ValueKind == JsonValueKind.String &&
                completedId.GetString() is { Length: 32 } historyId &&
                historyId.All(Uri.IsHexDigit))
                return new OverlayRequest("import-depot-to-steam", numericId, ItemId: historyId);
            if (action.GetString() == "desktop-queue-control" &&
                value.TryGetProperty("itemId", out var queueItem) &&
                queueItem.ValueKind == JsonValueKind.String &&
                queueItem.GetString() is { Length: 32 } item &&
                item.All(Uri.IsHexDigit) &&
                value.TryGetProperty("operation", out var queueOperation) &&
                queueOperation.ValueKind == JsonValueKind.String &&
                queueOperation.GetString() is "cancel" or "pause" or "resume" or "retry" or "remove")
                return new OverlayRequest("desktop-queue-control", numericId,
                    ItemId: item, Operation: queueOperation.GetString());
            if (action.GetString() == "set-overlay-setting" &&
                value.TryGetProperty("setting", out var setting) && setting.ValueKind == JsonValueKind.String &&
                value.TryGetProperty("value", out var settingValue) && settingValue.ValueKind == JsonValueKind.String)
                return new OverlayRequest("set-overlay-setting", numericId, Setting: setting.GetString(),
                    SettingValue: settingValue.GetString());
            if (action.GetString() is "replace-lua" or "cancel-import" or "sign-in" or "cancel-sign-in")
                return new OverlayRequest(action.GetString()!, numericId);
            if (action.GetString() == "switch-build" && value.TryGetProperty("buildHash", out var hash) &&
                hash.ValueKind == JsonValueKind.String && hash.GetString() is { Length: 64 } buildHash &&
                buildHash.All(Uri.IsHexDigit))
                return new OverlayRequest("switch-build", numericId, BuildHash: buildHash);
            if (action.GetString() is "save-preset" or "rename-build" or "delete-build" &&
                value.TryGetProperty("label", out var label) &&
                label.ValueKind == JsonValueKind.String &&
                label.GetString() is { Length: <= 80 } name)
            {
                string? build = null;
                if (action.GetString() is "rename-build" or "delete-build")
                {
                    if (!value.TryGetProperty("buildHash", out var buildHashValue) ||
                        buildHashValue.ValueKind != JsonValueKind.String ||
                        buildHashValue.GetString() is not { Length: 64 } valid ||
                        !valid.All(Uri.IsHexDigit)) return null;
                    build = valid;
                }
                return new OverlayRequest(action.GetString()!, numericId,
                    BuildHash: build, Label: name);
            }
            if (action.GetString() == "edit-depot" &&
                value.TryGetProperty("depotId", out var depotId) &&
                depotId.TryGetInt64(out long numericDepot) && numericDepot is > 0 and <= uint.MaxValue &&
                value.TryGetProperty("operation", out var operation) &&
                operation.ValueKind == JsonValueKind.String &&
                operation.GetString() is "enable" or "disable" or "pin" or "unpin")
                return new OverlayRequest("edit-depot", numericId,
                    DepotId: numericDepot, Setting: operation.GetString());
            if (action.GetString() == "revert-fix" && value.TryGetProperty("fixId", out var fixId) &&
                fixId.ValueKind == JsonValueKind.String && fixId.GetString() is { Length: > 0 and <= 256 } idText)
                return new OverlayRequest("revert-fix", numericId, FixId: idText);
            if (action.GetString() == "download-from-source" &&
                value.TryGetProperty("sourceName", out var source) &&
                source.ValueKind == JsonValueKind.String &&
                source.GetString() is { Length: > 0 and <= 128 } sourceName)
                return new OverlayRequest("download-from-source", numericId, SourceName: sourceName);
            return new OverlayRequest(action.GetString()!, numericId);
        }

        private async Task<string?> ReadSelectedFilePathAsync(CancellationToken ct)
        {
            var file = await EvaluateAsync(
                $"(() => {{ if (location.origin !== '{StoreOrigin}') return null; " +
                "const file = globalThis.luatoolsSelectedFile; globalThis.luatoolsSelectedFile = null; " +
                "return file ?? null; })()", ct, returnByValue: false);
            if (file is null || !file.Value.GetProperty("result").TryGetProperty("objectId", out var reference))
                return null;
            string? objectId = reference.GetString();
            if (objectId is null) return null;
            try
            {
                var info = await SendAsync(_socket, ++_requestId, "DOM.getFileInfo", new { objectId }, ct);
                string? path = info.GetProperty("path").GetString();
                return Path.IsPathFullyQualified(path ?? "") && LuaInstaller.IsInstallable(path!)
                    ? path : null;
            }
            finally
            {
                await SendAsync(_socket, ++_requestId, "Runtime.releaseObject", new { objectId }, ct);
            }
        }

        internal async Task ShowStatusAsync(string status, CancellationToken ct, OverlayRequest request,
            SettingsService? saved = null)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            string actionJson = JsonSerializer.Serialize(request.StatusKey);
            // Return the same four public preferences as the normal Store snapshot.
            // The next click must use the new value even before the next browser poll.
            string preferences = saved is null ? "null" : JsonSerializer.Serialize(new
                { saved.AutoUpdateApps, saved.DnsMode, saved.FastFetch, saved.DonateKeys });
            await EvaluateAsync(
                $"if (location.origin === '{StoreOrigin}') " +
                $"globalThis.luatoolsShowStatus?.({JsonSerializer.Serialize(status)}, {actionJson}, {request.AppId}, {preferences}); ",
                timeout.Token);
        }

        internal async Task FinishNavigationAsync(string action, long appId, CancellationToken ct)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            await EvaluateAsync(
                $"globalThis.luatoolsNavigationFinished?.({JsonSerializer.Serialize(action)}, {appId});",
                timeout.Token);
        }

        internal async Task ShowImportStatusAsync(string status, long pageId, CancellationToken ct,
            OverlayLuaReplacement.Review? preview = null)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            await EvaluateAsync(
                $"if (location.origin === '{StoreOrigin}') " +
                $"globalThis.luatoolsShowImportStatus?.({JsonSerializer.Serialize(status)}, {JsonSerializer.Serialize(preview)}, {pageId})",
                timeout.Token);
        }

        public void Dispose() => _socket.Dispose();
    }

    private static HashSet<long> ReadVisibleStoreApps(JsonElement tabs)
    {
        var apps = new HashSet<long>();
        foreach (var tab in tabs.EnumerateArray())
        {
            if (!tab.TryGetProperty("url", out var url) || !url.GetString().StartsWithStoreOrigin()) continue;
            if (SteamLinkParser.AppIdFrom(url.GetString()) is { } appId)
                apps.Add(appId);
        }
        return apps;
    }

    internal static bool IsLibraryRoute(string? url) =>
        url is not null && (url.StartsWith(LibraryRoutePrefix,
            StringComparison.OrdinalIgnoreCase) ||
            url.Equals(LibraryOrigin + "/routes/", StringComparison.OrdinalIgnoreCase));

    internal static bool IsLibraryShellTarget(JsonElement tab) =>
        tab.TryGetProperty("title", out var title) && title.GetString() == "Steam" &&
        tab.TryGetProperty("url", out var url) &&
        url.GetString()?.StartsWith("about:blank?", StringComparison.OrdinalIgnoreCase) == true &&
        url.GetString()!.Contains("browserType=4", StringComparison.Ordinal);

    internal static bool IsLibraryShellPage(string? url) =>
        url is not null && (url.Equals(LibraryOrigin + "/index.html", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith(LibraryOrigin + "/index.html?", StringComparison.OrdinalIgnoreCase));

    private static bool StartsWithStoreOrigin(this string? url) =>
        url?.StartsWith(StoreOrigin + "/", StringComparison.OrdinalIgnoreCase) == true;

    internal static bool IsMissingExecutionContext(string message) =>
        message.Contains("Cannot find context with specified id", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("Execution context was destroyed", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("Cannot find context with id", StringComparison.OrdinalIgnoreCase);

    internal static string ExplainCdpError(string method, JsonElement response)
    {
        if (!response.TryGetProperty("error", out var error) ||
            error.ValueKind != JsonValueKind.Object)
            return $"Steam browser rejected {method} without a reason.";
        string reason = error.TryGetProperty("message", out var message) &&
                        message.ValueKind == JsonValueKind.String
            ? message.GetString() ?? "unknown error" : "unknown error";
        reason = new string(reason.Where(c => !char.IsControl(c)).Take(240).ToArray());
        string code = error.TryGetProperty("code", out var number) &&
                      number.ValueKind == JsonValueKind.Number ? $" ({number.GetRawText()})" : "";
        return $"Steam browser rejected {method}{code}: {reason}";
    }

    private static async Task<JsonElement> SendAsync(ClientWebSocket socket, int id, string method,
        object parameters, CancellationToken ct)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new { id, method, @params = parameters });
        await socket.SendAsync(payload, WebSocketMessageType.Text, true, ct);
        byte[] buffer = new byte[4096];
        while (true)
        {
            using var message = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close)
                    throw new IOException("Steam closed the browser connection.");
                message.Write(buffer, 0, result.Count);
                if (message.Length > 65536) throw new IOException("Steam browser response was too large.");
            } while (!result.EndOfMessage);

            using var response = JsonDocument.Parse(message.ToArray());
            var root = response.RootElement;
            if (!root.TryGetProperty("id", out var responseId) || responseId.GetInt32() != id) continue;
            if (!root.TryGetProperty("result", out var data))
                throw new IOException(ExplainCdpError(method, root));
            return data.Clone();
        }
    }
}
