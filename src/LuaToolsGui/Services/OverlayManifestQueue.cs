using LuaToolsGui.Services.Downloads;
using static LuaToolsGui.Services.StandaloneOverlay;

namespace LuaToolsGui.Services;

/// <summary>
/// Serial manifest recovery for the standalone Steam Store overlay. The queue has no Avalonia
/// dependency, and a resumed job re-reads the current cache before fetching missing files.
/// Only the overlay host mutates its state; workers use cancellation tokens.
/// </summary>
internal sealed class OverlayManifestQueue(
    Func<GameState, CancellationToken, Task<JobResult>> fetch,
    CancellationToken stopping) : IAsyncDisposable
{
    internal enum State { Queued, Downloading, Pausing, Paused, Cancelling, Cancelled, Completed, Failed, Removed }

    internal sealed record Row(long AppId, string Title, State Status, string? Message)
    {
        public string Label => Status.ToString();
        public bool Pending => Status is State.Queued or State.Downloading or State.Pausing
            or State.Paused or State.Cancelling;
    }

    private sealed class Entry(long appId, string title, long position)
    {
        internal Row Row = new(appId, title, State.Queued, null);
        internal long Position = position;
        internal DateTimeOffset FinishedAt;
    }

    private readonly Dictionary<long, Entry> _entries = [];
    private (Entry Entry, Task<JobResult> Task, CancellationTokenSource Stop)? _active;
    private long _nextPosition;

    public Row? ForGame(long appId) =>
        _entries.TryGetValue(appId, out var entry) && entry.Row.Status != State.Removed
            ? entry.Row : null;

    public Row[] Snapshot() => _entries.Values
        .Where(entry => entry.Row.Status != State.Removed)
        .OrderBy(entry => entry.Row.Pending ? 0 : 1)
        .ThenBy(entry => entry.Position)
        .Select(entry => entry.Row)
        .ToArray();

    public bool Enqueue(GameState game)
    {
        if (!game.CanFetchManifests || ForGame(game.AppId)?.Pending == true) return false;
        _entries[game.AppId] = new Entry(game.AppId, game.Name, ++_nextPosition);
        return true;
    }

    public bool Control(long appId, string action)
    {
        if (!_entries.TryGetValue(appId, out var entry)) return false;
        var next = (action, entry.Row.Status) switch
        {
            ("pause-manifests", State.Queued) => State.Paused,
            ("pause-manifests", State.Downloading) => State.Pausing,
            ("resume-manifests", State.Paused) => State.Queued,
            ("cancel-manifests", State.Queued or State.Paused) => State.Cancelled,
            ("cancel-manifests", State.Downloading or State.Pausing) => State.Cancelling,
            ("remove-manifests", State.Completed or State.Cancelled or State.Failed) => State.Removed,
            _ => entry.Row.Status,
        };
        if (next == entry.Row.Status) return false;
        Update(entry, next);
        if (next == State.Queued) entry.Position = ++_nextPosition;
        if (next is State.Pausing or State.Cancelling) _active?.Stop.Cancel();
        return true;
    }

    public void RetryAfterSignIn()
    {
        foreach (var entry in _entries.Values.Where(e => e.Row.Status == State.Failed))
            entry.FinishedAt = DateTimeOffset.MinValue;
    }

    public void Advance(IReadOnlyList<GameState> games, DateTimeOffset now)
    {
        if (_active is { } active)
        {
            if (!active.Task.IsCompleted) return;
            JobResult? result = null;
            if (active.Task.IsCompletedSuccessfully) result = active.Task.Result;
            _ = active.Task.Exception; // observe a fault from a cancelled or failed worker
            var (state, message) = active.Entry.Row.Status switch
            {
                State.Pausing => (State.Paused, "Verified manifests already saved are kept."),
                State.Cancelling => (State.Cancelled, "Verified manifests already saved are kept."),
                _ => (result?.Ok == true ? State.Completed : State.Failed,
                    result?.Message ?? "Manifest synchronization failed."),
            };
            Update(active.Entry, state, message);
            active.Entry.FinishedAt = now;
            active.Stop.Dispose();
            _active = null;
        }

        if (stopping.IsCancellationRequested) return;

        var next = _entries.Values
            .Where(entry => entry.Row.Status == State.Queued)
            .MinBy(entry => entry.Position);
        if (next is null)
        {
            // Retry only failed or incomplete work after a cooldown. Explicit cancellation is sticky.
            var automatic = games.FirstOrDefault(game => game.LuaImported && game.CanFetchManifests &&
                (!_entries.TryGetValue(game.AppId, out var earlier) ||
                 (earlier.Row.Status is State.Failed or State.Completed &&
                  now - earlier.FinishedAt >= TimeSpan.FromMinutes(5))));
            if (automatic is null) return;
            Enqueue(automatic);
            next = _entries[automatic.AppId];
        }

        var current = games.FirstOrDefault(game => game.AppId == next.Row.AppId);
        if (current is not { CanFetchManifests: true })
        {
            Update(next, State.Completed, "No missing manifests need syncing.");
            next.FinishedAt = now;
            return;
        }

        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        Update(next, State.Downloading);
        _active = (next, Task.Run(() => fetch(current, cancellation.Token), cancellation.Token), cancellation);
    }

    private static void Update(Entry entry, State status, string? message = null) =>
        entry.Row = entry.Row with { Status = status, Message = message };

    public async ValueTask DisposeAsync()
    {
        if (_active is not { } active) return;
        await active.Stop.CancelAsync();
        try { await active.Task; }
        catch { /* host is shutting down */ }
        active.Stop.Dispose();
    }
}
