namespace LuaToolsGui.Services;

/// <summary>
/// One install attempt, with exactly one bounded retry only when Steam shows no state change.
/// A busy/staging/installed state must never receive a duplicate command.
/// </summary>
internal static class SteamInstallRequestProbe
{
    internal enum Outcome { DownloadStarted, AlreadyInstalled, NoProgress, SteamExited }
    internal static Task<Outcome> ExecuteAsync(Action send,
        Func<(SteamLibraryService.InstallState State, long Bytes)> inspect,
        long before, CancellationToken ct,
        Action? onRetry = null, int checks = 120, int retryAfter = 60,
        TimeSpan? pollEvery = null, Func<bool>? isSteamRunning = null, bool retry = true) =>
        ExecuteAsync(() => { send(); return Task.CompletedTask; }, inspect, before, ct,
            onRetry, checks, retryAfter, pollEvery, isSteamRunning, retry);

    internal static async Task<Outcome> ExecuteAsync(Func<Task> send,
        Func<(SteamLibraryService.InstallState State, long Bytes)> inspect,
        long before, CancellationToken ct,
        Action? onRetry = null, int checks = 120, int retryAfter = 60,
        TimeSpan? pollEvery = null, Func<bool>? isSteamRunning = null, bool retry = true)
    {
        if (checks < 1 || (retry && (retryAfter < 1 || retryAfter >= checks)))
            throw new ArgumentOutOfRangeException(nameof(retryAfter));
        if (pollEvery is { } interval && interval < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(pollEvery));
        ct.ThrowIfCancellationRequested();
        var (initialState, _) = inspect();
        if (initialState is SteamLibraryService.InstallState.Downloading or SteamLibraryService.InstallState.Staging)
            return Outcome.DownloadStarted;
        if (initialState == SteamLibraryService.InstallState.Installed)
            return Outcome.AlreadyInstalled;

        if (isSteamRunning?.Invoke() == false) return Outcome.SteamExited;
        await send();
        for (int attempt = 0; attempt < checks; attempt++)
        {
            await Task.Delay(pollEvery ?? TimeSpan.FromMilliseconds(500), ct);
            var (state, bytes) = inspect();
            if (state is SteamLibraryService.InstallState.Downloading or
                SteamLibraryService.InstallState.Staging || bytes > before)
                return Outcome.DownloadStarted;
            if (state == SteamLibraryService.InstallState.Installed)
                return Outcome.AlreadyInstalled;
            if (isSteamRunning?.Invoke() == false) return Outcome.SteamExited;
            if (retry && attempt == retryAfter - 1)
            {
                onRetry?.Invoke();
                await send();
            }
        }
        return Outcome.NoProgress;
    }
}
