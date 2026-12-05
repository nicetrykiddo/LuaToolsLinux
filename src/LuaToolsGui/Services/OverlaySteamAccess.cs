using System.Collections.Concurrent;

namespace LuaToolsGui.Services;

/// <summary>
/// The Store integration must not confuse an imported Lua with an account entitlement.
/// On-demand, read-only checks query the running Steam UI and fail closed on uncertainty.
/// </summary>
internal sealed class OverlaySteamAccess(CancellationToken stop,
    Func<long, CancellationToken, Task<bool?>>? check = null)
{
    internal sealed record State(long AppId, string Phase, string Message,
        DateTimeOffset? CheckedAtUtc = null)
    {
        // A changed Steam account invalidates stale UI checks. Steam performs its own
        // independent license verification when an installation is actually requested.
        public bool Allowed => Phase == "licensed" && CheckedAtUtc is { } checkedAt &&
            DateTimeOffset.UtcNow - checkedAt < TimeSpan.FromSeconds(90);
    }

    private readonly ConcurrentDictionary<long, State> _entries = [];
    private readonly Func<long, CancellationToken, Task<bool?>> _check =
        check ?? SlsSteamHealthProbe.GetSubscriptionAsync;

    internal State[] Snapshot() => _entries.Values.OrderBy(x => x.AppId).ToArray();
    internal bool IsLicensed(long appId) =>
        _entries.TryGetValue(appId, out var entry) && entry.Allowed;

    internal bool Check(long appId)
    {
        if (appId <= 0 || appId > uint.MaxValue || stop.IsCancellationRequested) return false;
        if (_entries.TryGetValue(appId, out var earlier) && earlier.Phase == "checking")
            return false;
        _entries[appId] = new(appId, "checking", "Checking Steam account access…");
        _ = Task.Run(async () =>
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                bool? subscribed = await _check(appId, timeout.Token);
                _entries[appId] = subscribed switch
                {
                    true => new(appId, "licensed",
                        "Steam reports an active subscription. You can request installation.",
                        DateTimeOffset.UtcNow),
                    false => new(appId, "unlicensed",
                        "Steam reports no active license for this app. Importing a Lua does not grant ownership."),
                    null => new(appId, "unknown",
                        "Could not verify a Steam license. Confirm your account access in Steam."),
                };
            }
            catch (OperationCanceledException)
            {
                _entries[appId] = new(appId, "unknown", "Steam access check timed out or stopped.");
            }
            catch
            {
                _entries[appId] = new(appId, "unknown", "Steam access check failed.");
            }
        });
        return true;
    }
}
