using LuaToolsGui.Services.Downloads;
using Microsoft.Extensions.Logging.Abstractions;

namespace LuaToolsGui.Services;

internal static class OverlayManifestFetch
{
    // Older pins can still be restored from a local copy or imported explicitly. Network
    // requests in this panel use only the versions that the Steam installation records.
    internal static bool NeedsFetch(StandaloneOverlay.GameState game, StandaloneOverlay.DepotState depot) =>
        (depot.CacheState is "Missing" or "Invalid") && depot.CacheManifest is not null &&
        (depot.HasLegacyCopy || (game.SteamInstallState == "Installed" &&
            depot.InstalledManifest == depot.CacheManifest));

    internal static async Task<JobResult> RunAsync(StandaloneOverlay.GameState game, SteamService steam,
        CancellationToken ct)
    {
        string? cache = steam.DepotCacheDir;
        if (cache is null) return new(false, "Steam’s manifest cache wasn’t found.");
        var candidates = game.Depots.Where(depot => NeedsFetch(game, depot)).ToArray();
        if (candidates.Length == 0) return new(true, "No eligible manifests need fetching.");

        int saved = 0, failed = 0, needsSignIn = 0;
        var auth = new AuthService();
        var api = new Lazy<LuaToolsApiClient>(() =>
            new(auth, new SteamAppInfoCache(new CacheService(), NullLogger<SteamAppInfoCache>.Instance), new CoverCache()));
        string? token = null;
        bool checkedSession = false;
        bool sessionUnavailable = false;
        foreach (var depot in candidates)
        {
            ct.ThrowIfCancellationRequested();
            string manifest = depot.CacheManifest!;
            if (depot.HasLegacyCopy && steam.LegacyDepotCacheDir is { } legacy &&
                !LuaInstaller.InstallManifestFile(Path.Combine(legacy, $"{depot.DepotId}_{manifest}.manifest"), cache).AnyFailed)
            {
                saved++;
                continue;
            }
            if (game.SteamInstallState != "Installed" || depot.InstalledManifest != manifest)
            {
                failed++;
                continue;
            }

            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(45));
                if (!checkedSession)
                {
                    checkedSession = true;
                    try { token = await auth.RestoreAccessTokenAsync(timeout.Token); }
                    catch (AuthException) { token = null; }
                    catch (Exception ex) when (!ct.IsCancellationRequested &&
                        ex is IOException or HttpRequestException or OperationCanceledException)
                    {
                        sessionUnavailable = true;
                    }
                }
                if (string.IsNullOrEmpty(token))
                {
                    if (sessionUnavailable) failed++;
                    else needsSignIn++;
                    continue;
                }
                await DepotManifestCache.FetchAsync(depot.DepotId, manifest, cache,
                    (stage, cancellationToken) => api.Value.DownloadDepotManifestAsync(depot.DepotId,
                        manifest, stage, cancellationToken, token), timeout.Token);
                saved++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.Unauthorized)
            {
                needsSignIn++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                or HttpRequestException or ApiException or OperationCanceledException)
            {
                failed++;
            }
        }

        string summary = $"Saved {saved} of {candidates.Length} manifest(s).";
        if (needsSignIn > 0) summary += " A valid lua.tools sign-in is needed. LuaTools will check again automatically.";
        if (failed > 0) summary += $" {failed} could not be saved. LuaTools will retry.";
        return new(saved == candidates.Length, summary);
    }
}
