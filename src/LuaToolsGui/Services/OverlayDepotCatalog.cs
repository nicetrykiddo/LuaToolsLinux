using System.Collections.Concurrent;
using LuaToolsGui.Services.Downloads;

namespace LuaToolsGui.Services;

/// <summary>
/// Store-overlay depot picker. No depot decryption keys are sent to Steam's webview.
/// All selected IDs are revalidated against current app-info and the installed Lua
/// by the desktop queue worker before a downloader is started.
/// </summary>
internal sealed class OverlayDepotCatalog(SteamService steam, CancellationToken stop)
{
    internal sealed record Option(long DepotId, long Size, string? Os, string? Language,
        string? ManifestId, bool CanDownload, string? BlockReason, bool Selected, string Label);
    internal sealed record View(long AppId, string Phase, string? Message, Option[] Depots);
    private readonly ConcurrentDictionary<long, View> _views = [];
    private readonly ConcurrentDictionary<long, byte> _loading = [];
    private readonly SteamDepotInfo _info = new();

    internal View? ForGame(long id) => _views.TryGetValue(id, out var view) ? view : null;
    internal View[] Snapshot() => _views.Values.ToArray();

    internal bool Load(long appId)
    {
        if (appId is <= 0 or > uint.MaxValue || !_loading.TryAdd(appId, 0)) return false;
        _views[appId] = new View(appId, "loading", "Loading depot metadata…", []);
        _ = Task.Run(async () =>
        {
            try
            {
                var lua = ReadLua(steam, appId);
                if (lua is null) { _views[appId] = new(appId, "failed", "Import the game's Lua first.", []); return; }
                var info = await _info.GetAsync(appId, stop);
                if (info is null) { _views[appId] = new(appId, "failed", "Steam depot metadata unavailable. Retry.", []); return; }
                var keys = lua.Entries
                    .Where(e => e.HasKey).Select(e => e.Id).ToHashSet();
                var depots = info.Depots.Where(d => keys.Contains(d.Id) && !d.IsShared)
                    .Select(d =>
                    {
                        string? gid = ManifestId(lua, d);
                        bool cached = gid is not null && HasManifest(steam, d.Id, gid);
                        bool selectable = gid is not null && (cached || AuthService.HasSavedSession);
                        string? reason = gid is null ? "No manifest ID available"
                            : selectable ? null : "Sign in to lua.tools to fetch the missing manifest";
                        bool windows = string.IsNullOrEmpty(d.Os) || d.Os.Contains("windows", StringComparison.OrdinalIgnoreCase);
                        bool selected = selectable && windows && !d.IsDlc &&
                            (string.IsNullOrEmpty(d.Language) ||
                             d.Language.Equals("english", StringComparison.OrdinalIgnoreCase));
                        return new Option(d.Id, d.Size, d.Os, d.Language, gid, selectable, reason,
                            selected, $"Depot {d.Id}");
                    }).ToArray();
                _views[appId] = new(appId, "ready",
                    depots.Length == 0 ? "No content depots with keys were found in the Lua." : null, depots);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex) { _views[appId] = new(appId, "failed", "Depot lookup failed: " + ex.Message, []); }
            finally { _loading.TryRemove(appId, out _); }
        }, stop);
        return true;
    }

    internal static LuaContents? ReadLua(SteamService steam, long appId) =>
        steam.StPlugInDir is { } dir
            ? LuaFileParser.Parse(Path.Combine(dir, appId + ".lua"), appId) : null;

    internal static string? ManifestId(LuaContents lua, ContentDepot d) =>
        lua.ActivePins.TryGetValue(d.Id, out var pinned) ? pinned :
        d.PublicManifestId ?? lua.CommentedPins.GetValueOrDefault(d.Id);

    private static bool HasManifest(SteamService steam, long id, string gid)
    {
        string filename = id + "_" + gid + ".manifest";
        return steam.DepotCacheDir is { } cache && File.Exists(Path.Combine(cache, filename));
    }

    internal static IReadOnlyList<DepotSelection>? ValidateSelection(
        LuaContents lua, AppDepotInfo info, IReadOnlyList<long> depotIds)
    {
        if (depotIds.Count is < 1 or > 32 || depotIds.Distinct().Count() != depotIds.Count)
            return null;
        var keyed = lua.Entries.Where(e => e.HasKey)
            .Select(e => e.Id).ToHashSet();
        var selected = new List<DepotSelection>();
        foreach (long id in depotIds)
        {
            var depot = info.Depots.FirstOrDefault(d => d.Id == id && !d.IsShared);
            if (depot is null || !keyed.Contains(id) || ManifestId(lua, depot) is not { } gid ||
                !ulong.TryParse(gid, out ulong parsed) || parsed == 0)
                return null;
            selected.Add(new DepotSelection(id, gid, null, depot.Size));
        }
        return selected;
    }
}
