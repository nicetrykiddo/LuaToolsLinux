using System.Collections.Concurrent;
using LuaToolsGui.Models;
using LuaToolsGui.Services.Downloads;
using Microsoft.Extensions.Logging.Abstractions;

namespace LuaToolsGui.Services;

/// <summary>
/// Headless Store-page add flow. Steam's Store webview and Avalonia share LuaTools' 
/// Steam directory, login and build vault; neither window is required for the other.
/// One operation per App ID prevents double downloads from multiple Steam tabs.
/// </summary>
internal sealed class OverlayStoreAdd(SteamService steam, SettingsService settings, CancellationToken stop)
{
    internal sealed record Source(string Name, string Label, bool CanDownload, string? Hint = null);
    internal sealed record View(long AppId, string Phase, string? Message, Source[] Sources,
        double? Progress = null, bool SteamInstallAttempt = false, int InstallRequests = 0)
    {
        public bool Busy => Phase is "checking" or "downloading" or "installing" or "registering";
    }

    private sealed class Entry(View initial)
    {
        internal View Current = initial;
        internal CancellationTokenSource? Cancellation;
        internal int InstallRequests;
    }

    private readonly ConcurrentDictionary<long, Entry> _entries = [];
    private readonly SemaphoreSlim _installGate = new(1, 1);
    private readonly SteamDepotInfo _depotInfo = new();

    internal View? ForGame(long appId) =>
        _entries.TryGetValue(appId, out var entry) ? Volatile.Read(ref entry.Current) : null;

    internal View[] Snapshot() => _entries.Values
        .Select(entry => Volatile.Read(ref entry.Current) with { InstallRequests = entry.InstallRequests }).ToArray();

    internal bool CheckSources(long appId)
    {
        if (!ValidAppId(appId) || stop.IsCancellationRequested) return false;
        var entry = _entries.GetOrAdd(appId, id =>
            new Entry(new View(id, "idle", null, [])));
        if (Volatile.Read(ref entry.Current).Busy) return false;
        var current = new View(appId, "checking", "Checking available sources…", []);
        Volatile.Write(ref entry.Current, current);
        _ = Task.Run(async () =>
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(25));
                var auth = new AuthService();
                var api = CreateApi(auth);
                var statuses = await api.CheckSourcesAsync(appId.ToString(), timeout.Token);
                // Keep all sources visible. Hubcap uses the user's separately configured key.
                string? hubcapKey = settings.HubcapApiKey;
                bool hasKey = !string.IsNullOrEmpty(hubcapKey);
                bool hubcapAvailable = hasKey &&
                    (await new HubcapService().CheckStatusAsync(hubcapKey!, appId.ToString(),
                        timeout.Token))?.ManifestFileExists == true;
                statuses["Sadie (Morrenus)"] = !hasKey ? "Requires API key" :
                    hubcapAvailable ? "available" : "unavailable";

                var sources = statuses.Select(kv =>
                {
                    bool premium = SourceMeta.Get(kv.Key).RequiresUserKey;
                    bool allowed = kv.Value == "available" && (!premium || hasKey);
                    return new Source(kv.Key, SourceMeta.Get(kv.Key).DisplayName ?? kv.Key,
                        allowed, allowed ? null : kv.Value);
                })
                    .OrderByDescending(source => source.CanDownload)
                    .ThenBy(source => source.Label, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                Volatile.Write(ref entry.Current, new View(appId, "ready",
                    sources.Any(source => source.CanDownload) ? null : "No sources available.",
                    sources));
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                Volatile.Write(ref entry.Current, new View(appId, "cancelled", "Stopped.", []));
            }
            catch (Exception ex)
            {
                Volatile.Write(ref entry.Current, new View(appId, "failed",
                    "Source lookup failed: " + ex.Message, []));
            }
        }, stop);
        return true;
    }

    internal bool StartDownload(long appId, string source)
    {
        if (!ValidAppId(appId) || string.IsNullOrWhiteSpace(source) ||
            !_entries.TryGetValue(appId, out var entry)) return false;
        var prior = Volatile.Read(ref entry.Current);
        if (prior.Phase != "ready" || !prior.Sources.Any(x => x.Name == source && x.CanDownload)) return false;

        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stop);
        entry.Cancellation?.Dispose();
        entry.Cancellation = cancellation;
        Volatile.Write(ref entry.Current, new View(appId, "downloading", "Connecting to lua.tools…",
            prior.Sources));
        _ = Task.Run(async () =>
        {
            string? staged = null;
            try
            {
                await using var appLock = await SharedDownloadLock.AcquireAppAsync(appId, cancellation.Token);
                var auth = new AuthService();
                bool hubcapSource = source == "Sadie (Morrenus)";
                if (!hubcapSource && !await auth.InitializeAsync())
                {
                    Volatile.Write(ref entry.Current, new View(appId, "failed",
                        "Sign in to lua.tools in the Account section, then retry.", prior.Sources));
                    return;
                }
                var api = CreateApi(auth);
                var progress = new ProgressRelay<DownloadProgress>(value =>
                {
                    var percent = value.Fraction is { } fraction
                        ? Math.Clamp(fraction * 100, 0, 100) : (double?)null;
                    Volatile.Write(ref entry.Current, new View(appId, "downloading",
                        "Downloading manifest bundle…", prior.Sources, percent));
                });
                var file = await ManifestImportPipeline.DownloadAsync(
                    api, new HubcapService(), settings, appId, source, null, hubcapSource,
                    progress, cancellation.Token);
                staged = file.FilePath;
                Volatile.Write(ref entry.Current, new View(appId, "installing",
                    "Importing Lua and depot manifests…", prior.Sources));
                await _installGate.WaitAsync(cancellation.Token);
                try
                {
                    var installer = new LuaInstaller(steam, settings, new CacheService(), new LuaVault(steam));
                    await using var installLock = await SharedDownloadLock.AcquireInstallAsync(cancellation.Token);
                    InstallResult result = ManifestImportPipeline.Import(installer, file, appId,
                        allowOverwrite: false, source: "Steam Store");
                    string? error = result.Error ?? (result.AnyFailed
                        ? "Some manifest files could not be installed." : null);
                    if (error is null && !result.LuaInstalled)
                        error = "No game Lua was installed. The bundle may only contain depot manifests.";
                    if (error is not null)
                    {
                        Volatile.Write(ref entry.Current, new View(appId, "failed", error,
                            prior.Sources));
                    }
                }
                finally { _installGate.Release(); }
                if (Volatile.Read(ref entry.Current).Phase != "failed")
                    await InstallInSteamAsync(appId, entry, prior.Sources, cancellation.Token);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                Volatile.Write(ref entry.Current, new View(appId, "cancelled",
                    "Download cancelled; installed game files were not removed.", prior.Sources));
            }
            catch (Exception ex)
            {
                Volatile.Write(ref entry.Current, new View(appId, "failed",
                    "Import failed: " + ex.Message, prior.Sources));
            }
            finally
            {
                if (staged is not null)
                    ManifestJobFactory.DeleteStaged(staged);
            }
        });
        return true;
    }

    internal bool StartInstall(long appId)
    {
        if (!ValidAppId(appId) || stop.IsCancellationRequested) return false;
        var entry = _entries.GetOrAdd(appId, id => new Entry(new View(id, "idle", null, [])));
        var prior = Volatile.Read(ref entry.Current);
        if (prior.Busy) return false;
        entry.InstallRequests++;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stop);
        entry.Cancellation?.Dispose();
        entry.Cancellation = cancellation;
        Volatile.Write(ref entry.Current, new View(appId, "registering",
            "Registering game with Steam…", prior.Sources, SteamInstallAttempt: true));
        _ = Task.Run(async () =>
        {
            try
            {
                await using var held = await SharedDownloadLock.AcquireAppAsync(appId, cancellation.Token);
                await InstallInSteamAsync(appId, entry, prior.Sources, cancellation.Token);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                Volatile.Write(ref entry.Current, new View(appId, "cancelled",
                    "Steam install request cancelled.", prior.Sources, SteamInstallAttempt: true));
            }
            catch (Exception ex)
            {
                Volatile.Write(ref entry.Current, new View(appId, "failed",
                    "Steam install request failed: " + ex.Message, prior.Sources, SteamInstallAttempt: true));
            }
        }, cancellation.Token);
        return true;
    }

    private async Task InstallInSteamAsync(long appId, Entry entry, Source[] sources,
        CancellationToken ct)
    {
        Volatile.Write(ref entry.Current, new View(appId, "registering",
            "Registering imported Lua with Steam…", sources, SteamInstallAttempt: true));
        if (!steam.HasSlsSteam)
        {
            Volatile.Write(ref entry.Current, new View(appId, "failed",
                "Lua imported, but SLSsteam is not configured. Set it up in Mode, then retry Install with LuaTools.", sources, SteamInstallAttempt: true));
            return;
        }
        string? preflight = await SteamSessionPreflight.EnsureSlsAsync(steam, ct);
        if (preflight is not null)
        {
            Volatile.Write(ref entry.Current, new View(appId, "failed",
                "Lua imported. " + preflight, sources, SteamInstallAttempt: true));
            return;
        }
        try
        {
            string? luaPath = new LuaInstaller(steam, settings, new CacheService(),
                new LuaVault(steam)).ReadInstalledLua(appId);
            var lua = luaPath is null ? null : LuaFileParser.Parse(luaPath, appId);
            if (lua is null)
            {
                Volatile.Write(ref entry.Current, new View(appId, "failed",
                    "No valid imported Lua was found for this game.", sources, SteamInstallAttempt: true));
                return;
            }
            long? reloadAt = SlsConfigReloadProbe.Snapshot();
            SlsGameRegistration.Prepared registration;
            try
            {
                registration = SlsGameRegistration.RegisterFile(SlsManifestPinSync.ConfigPath, appId, lua);
            }
            catch (SlsGameRegistration.ManifestConflictException conflict)
            {
                // ManifestIds is shared by all games. Only replace a saved pin
                // after confirming that this game's own depot supplied it.
                var info = await _depotInfo.GetAsync(appId, ct);
                ct.ThrowIfCancellationRequested();
                var ownDepots = info?.Depots.Where(depot => !depot.IsShared && !depot.IsDlc)
                    .Select(depot => depot.Id).ToHashSet();
                if (ownDepots?.Contains(conflict.DepotId) != true) throw;
                reloadAt = SlsConfigReloadProbe.Snapshot();
                registration = SlsGameRegistration.RegisterFile(SlsManifestPinSync.ConfigPath,
                    appId, lua, ownDepots);
            }
            if (registration.RequiresPluginRestart)
            {
                Volatile.Write(ref entry.Current, new View(appId, "failed",
                    "Lua registered. Restart Steam through SLSsteam, then retry Install with LuaTools.", sources, SteamInstallAttempt: true));
                return;
            }
            Volatile.Write(ref entry.Current, new View(appId, "registering",
                "Waiting for SLSsteam to load the game registration…", sources,
                SteamInstallAttempt: true));
            bool reloaded = await SlsConfigReloadProbe.ConfirmConfigAsync(
                reloadAt, registration.ConfigChanged, ct);
            if (!reloaded)
            {
                Volatile.Write(ref entry.Current, new View(appId, "failed",
                    "Lua metadata was saved. Restart Steam through SLSsteam to load it, then retry the install.",
                    sources, SteamInstallAttempt: true));
                return;
            }
            var library = new SteamLibraryService(steam);
            long before = library.EnumerateTracked().FirstOrDefault(g => g.AppId == appId)?.BytesDownloaded ?? 0;
            Volatile.Write(ref entry.Current, new View(appId, "registering",
                "Requesting Steam download…", sources, SteamInstallAttempt: true));
            var installState = await SteamInstallRequestProbe.ExecuteAsync(
                () => SlsSteamPipe.Send($"install|{appId}|0"),
                () =>
                {
                    var game = library.EnumerateTracked().FirstOrDefault(g => g.AppId == appId);
                    return (game?.State ?? SteamLibraryService.InstallState.NotStarted,
                        game?.BytesDownloaded ?? 0);
                }, before, ct, onRetry: () => Volatile.Write(ref entry.Current,
                    new View(appId, "registering",
                        "Steam did not acknowledge the first install request. Retrying once…",
                        sources, SteamInstallAttempt: true)),
                isSteamRunning: SteamService.IsSteamRunning);
            string phase = installState is SteamInstallRequestProbe.Outcome.DownloadStarted or
                SteamInstallRequestProbe.Outcome.AlreadyInstalled ? "completed" : "failed";
            string message = installState switch
            {
                SteamInstallRequestProbe.Outcome.DownloadStarted =>
                    "Steam download started. Track it in Steam Downloads.",
                SteamInstallRequestProbe.Outcome.AlreadyInstalled =>
                    "Steam reports this game is already installed.",
                SteamInstallRequestProbe.Outcome.SteamExited =>
                    "Steam closed before installation started. Reopen Steam and retry.",
                _ => "Steam has not reported download progress yet. Check Steam Downloads before retrying."
            };
            Volatile.Write(ref entry.Current, new View(appId, phase, message, sources,
                phase == "completed" ? 100 : null, true));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or
            UnauthorizedAccessException or ArgumentException)
        {
            Volatile.Write(ref entry.Current, new View(appId, "failed",
                "Lua imported, but Steam installation could not start: " + ex.Message, sources, SteamInstallAttempt: true));
        }
    }

    internal bool GenerateDlc(long appId)
    {
        if (!ValidAppId(appId) || stop.IsCancellationRequested) return false;
        var entry = _entries.GetOrAdd(appId, id =>
            new Entry(new View(id, "idle", null, [])));
        var prior = Volatile.Read(ref entry.Current);
        if (prior.Busy) return false;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stop);
        entry.Cancellation?.Dispose();
        entry.Cancellation = cancellation;
        Volatile.Write(ref entry.Current, new View(appId, "downloading",
            "Checking DLC metadata…", prior.Sources));
        _ = Task.Run(async () =>
        {
            string? staged = null;
            try
            {
                await using var appLock = await SharedDownloadLock.AcquireAppAsync(appId,
                    cancellation.Token);
                var auth = new AuthService();
                if (!await auth.InitializeAsync())
                {
                    Volatile.Write(ref entry.Current, new View(appId, "failed",
                        "Sign in to lua.tools to generate DLC metadata.", prior.Sources));
                    return;
                }
                var api = CreateApi(auth);
                var details = await api.GetDetailsAsync(appId.ToString(), cancellation.Token);
                if (details is not { IsDlc: true, BaseAppId: not null } ||
                    !long.TryParse(details.BaseAppId, out long baseAppId) ||
                    !ValidAppId(baseAppId))
                {
                    Volatile.Write(ref entry.Current, new View(appId, "failed",
                        "This Store page is not a supported DLC app.", prior.Sources));
                    return;
                }
                var dlc = await api.GetDlcInfoAsync(appId.ToString(),
                    baseAppId.ToString(), cancellation.Token);
                if (dlc is null || dlc.DepotCount == 0)
                {
                    Volatile.Write(ref entry.Current, new View(appId, "failed",
                        "No DLC depot metadata is available for this app.", prior.Sources));
                    return;
                }
                var progress = new ProgressRelay<DownloadProgress>(value =>
                {
                    double? percent = value.Fraction is { } fraction
                        ? Math.Clamp(fraction * 100, 0, 100) : null;
                    Volatile.Write(ref entry.Current, new View(appId, "downloading",
                        "Generating DLC metadata…", prior.Sources, percent));
                });
                var file = await api.GenerateDlcAsync(appId.ToString(),
                    baseAppId.ToString(), details.Name, progress, cancellation.Token);
                staged = file.FilePath;
                await _installGate.WaitAsync(cancellation.Token);
                try
                {
                    await using var write = await SharedDownloadLock.AcquireInstallAsync(
                        cancellation.Token);
                    var installer = new LuaInstaller(steam, settings, new CacheService(),
                        new LuaVault(steam));
                    var result = ManifestImportPipeline.Import(installer, file, appId,
                        allowOverwrite: false, source: "Steam Store DLC");
                    bool ok = result.LuaInstalled && !result.AnyFailed;
                    Volatile.Write(ref entry.Current, new View(appId,
                        ok ? "completed" : "failed",
                        ok ? "DLC Lua metadata imported. Restart Steam to apply it." :
                            result.Error ?? "DLC metadata import failed.", prior.Sources,
                        ok ? 100 : null));
                }
                finally { _installGate.Release(); }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                Volatile.Write(ref entry.Current, new View(appId, "cancelled",
                    "DLC metadata generation cancelled.", prior.Sources));
            }
            catch (Exception ex)
            {
                Volatile.Write(ref entry.Current, new View(appId, "failed",
                    "DLC metadata generation failed: " + ex.Message, prior.Sources));
            }
            finally
            {
                if (staged is not null) ManifestJobFactory.DeleteStaged(staged);
            }
        }, cancellation.Token);
        return true;
    }

    internal bool Cancel(long appId)
    {
        if (!_entries.TryGetValue(appId, out var entry)) return false;
        if (Volatile.Read(ref entry.Current).Phase != "downloading") return false;
        entry.Cancellation?.Cancel();
        return true;
    }

    internal static bool ValidAppId(long id) => id > 0 && id <= uint.MaxValue;

    private static LuaToolsApiClient CreateApi(AuthService auth) =>
        new(auth, new SteamAppInfoCache(new CacheService(),
            NullLogger<SteamAppInfoCache>.Instance), new CoverCache());
}
