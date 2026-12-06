using System.Diagnostics;

namespace LuaToolsGui.Services;

/// <summary>Bounded startup and exit grace periods cover the native client's re-exec.
/// No watcher process remains running after the session ends.</summary>
internal static class SteamSessionLifetime
{
    internal static readonly TimeSpan StartupGrace = TimeSpan.FromSeconds(12);
    internal static readonly TimeSpan ExitGrace = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);

    internal static async Task<bool> WaitForStartAsync(Func<bool> isRunning,
        TimeSpan grace, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        while (!ct.IsCancellationRequested)
        {
            if (isRunning()) return true;
            if (clock.Elapsed >= grace) return false;
            await Task.Delay(CheckInterval, ct);
        }
        return false;
    }

    internal static bool HasExpired(TimeSpan? absentFor, TimeSpan grace) =>
        absentFor is { } duration && duration >= grace;

    internal static async Task RunAsync()
    {
        if (!OperatingSystem.IsLinux() || OverlayAutoStart.IsDisabled()) return;
        using var session = new CancellationTokenSource();
        if (!await WaitForStartAsync(OverlayAutoStart.IsSteamRunningForCurrentUser,
                StartupGrace, session.Token)) return;
        var monitor = MonitorAsync(session);
        try { await StandaloneOverlay.RunAsync(session.Token); }
        finally
        {
            session.Cancel();
            await monitor;
        }
    }

    private static async Task MonitorAsync(CancellationTokenSource session)
    {
        var absent = new Stopwatch();
        try
        {
            while (!session.IsCancellationRequested)
            {
                if (OverlayAutoStart.IsSteamRunningForCurrentUser()) absent.Reset();
                else if (!absent.IsRunning) absent.Start();
                if (HasExpired(absent.IsRunning ? absent.Elapsed : null, ExitGrace))
                {
                    session.Cancel();
                    return;
                }
                await Task.Delay(CheckInterval, session.Token);
            }
        }
        catch (OperationCanceledException) when (session.IsCancellationRequested) { }
    }
}
