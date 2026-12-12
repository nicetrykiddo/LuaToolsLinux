using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using LuaToolsGui.Models;

namespace LuaToolsGui.Services;

/// <summary>Only public, per-game fix metadata. No auth, downloads or filesystem changes.</summary>
internal sealed class OverlayFixCatalog(CancellationToken stopping)
{
    internal sealed record Fix(string Id, string Title, string? Description, bool HasManifest,
        bool HasFix, string? CreatedAt, string? ManifestFilename, string? FixFilename);
    internal sealed record View(long AppId, string Phase, string? Message, Fix[] Fixes, long RequestId = 0);
    private sealed class Entry(long appId)
    {
        internal View Current = new(appId, "idle", null, []);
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
            var pending = new View(appId, "checking", "Checking fix catalog…", [], current.RequestId + 1);
            Volatile.Write(ref entry.Current, pending);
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
                        Volatile.Write(ref entry.Current, pending with { Phase = "ready", Message = null });
                        return;
                    }
                    response.EnsureSuccessStatusCode();
                    var data = await response.Content.ReadFromJsonAsync<DenuvoFixesResponse>(
                        cancellationToken: stopping);
                    Volatile.Write(ref entry.Current, pending with
                    {
                        Phase = "ready", Message = null, Fixes = ReadFixes(data)
                    });
                }
                catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or
                    System.Text.Json.JsonException or NotSupportedException or IOException)
                {
                    Volatile.Write(ref entry.Current, pending with
                    {
                        Phase = "failed", Message = "Could not load fixes: " + ex.Message
                    });
                }
            }, stopping);
            return true;
        }
    }

    // A malformed catalog row must not leave the page stuck on "Checking fix catalog".
    internal static Fix[] ReadFixes(DenuvoFixesResponse? data) =>
        data?.Fixes?.Where(fix => fix is { Id.Length: > 0 and <= 128 } &&
                !string.IsNullOrWhiteSpace(fix.Id) && !string.IsNullOrWhiteSpace(fix.Title))
            .Take(30)
            .Select(fix => new Fix(fix.Id, fix.Title.Length > 200 ? fix.Title[..200] : fix.Title,
                fix.Description?.Length > 800 ? fix.Description[..800] : fix.Description,
                fix.HasManifest, fix.HasFix, fix.CreatedAt,
                fix.ManifestFilename, fix.FixFilename)).ToArray() ?? [];
}
