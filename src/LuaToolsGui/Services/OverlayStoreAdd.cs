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
        double? Progress = null, bool SteamInstallAttempt = false, int RequestId = 0)
    {
        public bool Busy => Phase is "checking" or "downloading" or "installing" or "registering";
    }

    private sealed class Entry(View initial)
    {
        internal View Current = initial;
        internal CancellationTokenSource? Cancellation;
        internal int RequestId;
    }

    private readonly ConcurrentDictionary<long, Entry> _entries = [];
    private readonly SemaphoreSlim _installGate = new(1, 1);

    internal View? ForGame(long appId) =>
        _entries.TryGetValue(appId, out var entry) ? Volatile.Read(ref entry.Current) : null;

    internal View[] Snapshot() => _entries.Values
        .Select(entry => Volatile.Read(ref entry.Current) with { RequestId = entry.RequestId }).ToArray();

    internal bool CheckSources(long appId)
    {
        if (!ValidAppId(appId) || stop.IsCancellationRequested) return false;
        var entry = _entries.GetOrAdd(appId, id =>
            new Entry(new View(id, "idle", null, [])));
        if (Volatile.Read(ref entry.Current).Busy) return false;
        entry.RequestId++;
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

        entry.RequestId++;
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
                InstallResult result;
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
                    result = ManifestImportPipeline.Import(installer, file, appId,
                        allowOverwrite: false, source: "Steam Store");
                }
                finally { _installGate.Release(); }
                string? error = result.Error ?? (result.AnyFailed
                    ? "Some manifest files could not be imported." : null);
                if (error is null && !result.LuaInstalled)
                    error = "No game Lua was imported. The bundle may only contain depot manifests.";
                string summary = result.ManifestCount switch
                {
                    0 => "Lua imported.",
                    1 => "Lua and 1 depot manifest imported.",
                    _ => $"Lua and {result.ManifestCount} depot manifests imported.",
                };
                Volatile.Write(ref entry.Current, error is null
                    ? new View(appId, "completed", summary, prior.Sources, 100)
                    : new View(appId, "failed", error, prior.Sources));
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
        entry.RequestId++;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stop);
        entry.Cancellation?.Dispose();
        entry.Cancellation = cancellation;
        Volatile.Write(ref entry.Current, new View(appId, "registering",
            "Preparing Steam installation…", prior.Sources, SteamInstallAttempt: true));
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
        });
        return true;
    }

    private async Task InstallInSteamAsync(long appId, Entry entry, Source[] sources,
        CancellationToken ct)
    {
        Volatile.Write(ref entry.Current, new View(appId, "registering",
            "Preparing Steam installation…", sources, SteamInstallAttempt: true));
        try
        {
            string? luaPath = new LuaInstaller(steam, settings, new CacheService(),
                new LuaVault(steam)).ReadInstalledLua(appId);
            var lua = luaPath is null ? null : LuaFileParser.Parse(luaPath, appId);
            if (lua is null || lua.BaseAppId != appId)
            {
                Volatile.Write(ref entry.Current, new View(appId, "failed",
                    "No valid imported Lua was found for this game.", sources, SteamInstallAttempt: true));
                return;
            }

            var options = NativeSteamOperations.ReadSlsOptions(SlsConfig.ConfigPath);
            bool hasApiSession = options?.ApiEnabled == true &&
                NativeSlsInstallation.Find() is { } installation &&
                File.Exists(SlsSteamPipe.DefaultPath) &&
                SteamSessionPreflight.Inspect(expectedModulePath: installation.ModulePath) ==
                    SteamSessionPreflight.HookState.Loaded;
            var route = NativeSteamOperations.SelectInstallRoute(lua.ActivePins, options, hasApiSession);
            if (route == NativeSteamOperations.InstallRoute.DownloadDepots)
            {
                Volatile.Write(ref entry.Current, new View(appId, "failed",
                    "This pinned build requires matching SLSsteam manifest settings and an active SLSsteam API. " +
                    "Use Builds → Download depots in LuaTools to download the selected version separately.",
                    sources, SteamInstallAttempt: true));
                return;
            }

            bool useApi = route == NativeSteamOperations.InstallRoute.SlsApi;
            var library = new SteamLibraryService(steam);
            SteamLibraryService.TrackedGame? ReadGame() =>
                library.EnumerateTracked().FirstOrDefault(game => game.AppId == appId);
            long before = ReadGame()?.BytesDownloaded ?? 0;
            Volatile.Write(ref entry.Current, new View(appId, "registering",
                useApi ? "Requesting Steam download…" : "Confirm the install in Steam's install dialog.",
                sources, SteamInstallAttempt: true));
            var installState = await SteamInstallRequestProbe.ExecuteAsync(async () =>
                {
                    if (useApi)
                    {
                        if (lua.HasActivePins && NativeSteamOperations.ReadSlsOptions(SlsConfig.ConfigPath)
                                ?.Matches(lua.ActivePins) != true)
                            throw new IOException("SLSsteam manifest settings changed. Use Builds → Download depots to get the selected version separately.");
                        SlsSteamPipe.Send($"install|{appId}|0");
                    }
                    else
                    {
                        string uri = NativeSteamOperations.Url(NativeSteamOperations.Operation.OpenInstallDialog,
                            appId)!;
                        await StandaloneOverlay.OpenGameActionAsync(uri, ct, forwardToSteam: true);
                    }
                },
                () =>
                {
                    var game = ReadGame();
                    return (game?.State ?? SteamLibraryService.InstallState.NotStarted,
                        game?.BytesDownloaded ?? 0);
                }, before, ct, onRetry: () => Volatile.Write(ref entry.Current,
                    new View(appId, "registering",
                        "Steam did not acknowledge the first install request. Retrying once…",
                        sources, SteamInstallAttempt: true)),
                isSteamRunning: SteamService.IsSteamRunning, retry: useApi);

            // Steam can report Installed before we send a request. Check the actual depots before
            // describing an already installed copy as matching a pinned selection.
            var installed = installState == SteamInstallRequestProbe.Outcome.AlreadyInstalled
                ? ReadGame() : null;
            bool installedWrongBuild = installed is not null && lua.ActivePins.Any(pin =>
                installed.InstalledDepots.GetValueOrDefault(pin.Key) != pin.Value);
            bool completed = !installedWrongBuild && installState is
                SteamInstallRequestProbe.Outcome.DownloadStarted or SteamInstallRequestProbe.Outcome.AlreadyInstalled;
            string message = installState switch
            {
                SteamInstallRequestProbe.Outcome.DownloadStarted =>
                    "Steam download started. Track it in Steam Downloads.",
                SteamInstallRequestProbe.Outcome.AlreadyInstalled when installedWrongBuild =>
                    "Steam has a different build installed. Use Builds → Download depots to get the selected version separately.",
                SteamInstallRequestProbe.Outcome.AlreadyInstalled =>
                    "Steam reports this game is already installed.",
                SteamInstallRequestProbe.Outcome.SteamExited =>
                    "Steam closed before installation started. Reopen Steam and retry.",
                _ when !useApi =>
                    "Steam has not started downloading. Check its install dialog or install the game from your Steam Library.",
                _ => "Steam has not reported download progress yet. Check Steam Downloads before retrying."
            };
            Volatile.Write(ref entry.Current, new View(appId, completed ? "completed" : "failed", message, sources,
                completed ? 100 : null, true));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or
            UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception)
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
        entry.RequestId++;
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
        });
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
