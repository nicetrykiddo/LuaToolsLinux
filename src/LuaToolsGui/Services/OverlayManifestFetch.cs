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

    internal static async Task<string> RunAsync(StandaloneOverlay.GameState game, SteamService steam,
        CancellationToken ct)
    {
        string? cache = steam.DepotCacheDir;
        if (cache is null) return "Steam’s manifest cache wasn’t found.";
        var candidates = game.Depots.Where(depot => NeedsFetch(game, depot)).ToArray();
        if (candidates.Length == 0) return "No eligible manifests need fetching.";

        int saved = 0, failed = 0, needsSignIn = 0;
        var api = new Lazy<LuaToolsApiClient>(() =>
            new(new AuthService(), new SteamAppInfoCache(new CacheService(), NullLogger<SteamAppInfoCache>.Instance),
                new CoverCache()));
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

            string? token = AuthService.ReadUnexpiredAccessToken();
            if (string.IsNullOrEmpty(token))
            {
                needsSignIn++;
                continue;
            }
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(45));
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
        if (needsSignIn > 0) summary += " Open LuaTools to refresh your sign-in, then retry.";
        if (failed > 0) summary += $" {failed} could not be saved. Retry or import the files.";
        return summary;
    }
}
