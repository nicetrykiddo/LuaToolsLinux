using System.Collections.Concurrent;

namespace LuaToolsGui.Services;

/// <summary>
/// Steam's Store view of the same SteamBuildHistory reader used by desktop Builds.
/// Queries are explicit and scoped to an App ID, not an automatic polling feed.
/// </summary>
internal sealed class OverlayBuildHistory(SteamBuildHistory history, CancellationToken stopping)
{
    internal sealed record State(long AppId, bool Loading, SteamBuildHistory.Build[] Builds,
        string? Message);

    private readonly ConcurrentDictionary<long, State> _states = [];

    internal State[] Snapshot() => _states.Values.OrderBy(x => x.AppId).ToArray();

    internal bool Load(long appId)
    {
        if (appId <= 0 || appId > uint.MaxValue || stopping.IsCancellationRequested) return false;
        if (_states.TryGetValue(appId, out var existing) && existing.Loading) return false;
        _states[appId] = new State(appId, true, [], null);
        _ = Task.Run(async () =>
        {
            try
            {
                var response = await history.GetAsync(appId, stopping);
                _states[appId] = new State(appId, false, response.Builds,
                    response.Error ?? "SteamDB RSS is cached and may omit older records.");
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                _states[appId] = new State(appId, false, [], "History request stopped.");
            }
            catch (Exception)
            {
                _states[appId] = new State(appId, false, [], "History request failed.");
            }
        });
        return true;
    }
}
