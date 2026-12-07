using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using LuaToolsGui.Models;

namespace LuaToolsGui.Services;

/// <summary>Only public, per-game fix metadata. No auth, downloads or filesystem changes.</summary>
internal sealed class OverlayFixCatalog(CancellationToken stopping)
{
    internal sealed record Fix(string Id, string Title, string? Description, bool HasManifest,
        bool HasFix, string? CreatedAt);
    internal sealed record View(long AppId, string Phase, string? Message, Fix[] Fixes);
    private sealed class Entry(long appId)
    {
        internal View Current = new(appId, "idle", null, []);
        internal DateTimeOffset LastFetchedAt;
    }

    private readonly ConcurrentDictionary<long, Entry> _entries = [];
    internal View[] Snapshot() => _entries.Values.Select(e => Volatile.Read(ref e.Current)).ToArray();

    internal bool Check(long appId)
    {
        if (appId is <= 0 or > uint.MaxValue || stopping.IsCancellationRequested) return false;
        var entry = _entries.GetOrAdd(appId, id => new Entry(id));
        lock (entry)
        {
            var current = Volatile.Read(ref entry.Current);
            if (current.Phase == "checking") return false;
            if (current.Phase == "ready" &&
                DateTimeOffset.UtcNow - entry.LastFetchedAt < TimeSpan.FromMinutes(5)) return false;
            Volatile.Write(ref entry.Current, new View(appId, "checking", "Checking fix catalog…", []));
            _ = Task.Run(async () =>
            {
                try
                {
                    using var http = AppHttp.Create(TimeSpan.FromSeconds(15),
                        new Uri(AppConfig.ApiBaseUrl));
                    using var response = await http.GetAsync(
                        "/api/denuvo/fixes?appid=" + appId, stopping);
                    if (response.StatusCode == HttpStatusCode.NotFound)
                    {
                        Volatile.Write(ref entry.Current, new View(appId, "ready", null, []));
                        entry.LastFetchedAt = DateTimeOffset.UtcNow;
                        return;
                    }
                    response.EnsureSuccessStatusCode();
                    var data = await response.Content.ReadFromJsonAsync<DenuvoFixesResponse>(
                        cancellationToken: stopping);
                    var fixes = data?.Fixes.Take(30)
                        .Select(fix => new Fix(fix.Id, fix.Title,
                            fix.Description?.Length > 800 ? fix.Description[..800] : fix.Description,
                            fix.HasManifest, fix.HasFix, fix.CreatedAt)).ToArray() ?? [];
                    Volatile.Write(ref entry.Current, new View(appId, "ready", null, fixes));
                    entry.LastFetchedAt = DateTimeOffset.UtcNow;
                }
                catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or
                    System.Text.Json.JsonException or NotSupportedException)
                {
                    Volatile.Write(ref entry.Current, new View(appId, "failed",
                        "Could not load fixes: " + ex.Message, []));
                }
            }, stopping);
            return true;
        }
    }
}
