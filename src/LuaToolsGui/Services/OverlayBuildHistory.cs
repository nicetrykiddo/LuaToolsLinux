using System.Collections.Concurrent;

namespace LuaToolsGui.Services;

/// <summary>
/// Steam's Store view of the same SteamBuildHistory reader used by desktop Builds.
/// Queries are explicit and scoped to an App ID, not an automatic polling feed.
/// </summary>
internal sealed class OverlayBuildHistory(SteamBuildHistory history, CancellationToken stopping)
{
    internal sealed record State(long AppId, bool Loading, SteamBuildHistory.Build[] Builds,
        string? Message, long RequestId);

    private readonly ConcurrentDictionary<long, State> _states = [];
    private long _requestId;

    internal State[] Snapshot() => _states.Values.OrderBy(x => x.AppId).ToArray();

    internal bool Load(long appId)
    {
        if (appId <= 0 || appId > uint.MaxValue || stopping.IsCancellationRequested) return false;
        _states.TryGetValue(appId, out var existing);
        if (existing?.Loading == true) return false;
        var pending = new State(appId, true, existing?.Builds ?? [], null,
            Interlocked.Increment(ref _requestId));
        if (!(existing is null ? _states.TryAdd(appId, pending) : _states.TryUpdate(appId, pending, existing)))
            return false;
        _ = Task.Run(async () =>
        {
            try
            {
                var response = await history.GetAsync(appId, stopping);
                _states[appId] = pending with
                {
                    Loading = false,
                    Builds = response.Builds,
                    Message = response.Error ?? SteamBuildHistory.RecentRecordsMessage,
                };
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                _states[appId] = pending with { Loading = false, Message = "History request stopped." };
            }
            catch (Exception)
            {
                _states[appId] = pending with
                {
                    Loading = false,
                    Message = "History request failed. Open full history in your browser.",
                };
            }
        });
        return true;
    }
}
