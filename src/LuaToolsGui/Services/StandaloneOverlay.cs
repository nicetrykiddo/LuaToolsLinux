using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using LuaToolsGui.Platform;
using LuaToolsGui.Services.Downloads;

namespace LuaToolsGui.Services;

/// <summary>Steam Store overlay host. Runs without Avalonia or the desktop app's HTTP backend.</summary>
internal static class StandaloneOverlay
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(2) };

    internal sealed record DepotState(long DepotId, string? InstalledManifest, string? LuaManifest,
        string LuaState, string? CacheManifest, string? CacheState);
    internal sealed record FixState(string Id, string AppliedAt, int FileCount);

    internal sealed record GameState(long AppId, string Name, bool SteamFilesPresent,
        string? LuaFile, bool LuaParsed, DepotState[] Depots, FixState[] Fixes,
        string SteamInstallState, long BytesDownloaded, long BytesToDownload)
    {
        public bool LuaImported => LuaFile is not null;
        public int PinnedManifests => Depots.Count(depot => depot.LuaState == "Pinned");
        public int ValidPinnedManifests => Depots.Count(depot =>
            depot.LuaState == "Pinned" && depot.CacheState == "Valid");
    }

    /// <summary>Read the local Steam and LuaTools state without starting the desktop app.</summary>
    internal static GameState[] ReadGames(SteamService steam, SteamLibraryService library)
    {
        var installed = library.EnumerateTracked()
            .GroupBy(game => game.AppId)
            .Select(group => group.OrderByDescending(game => game.State).First())
            .ToDictionary(g => g.AppId);
        var managed = new Dictionary<long, string>();
        if (steam.StPlugInDir is { } luaDir)
        {
            try
            {
                foreach (var (appId, path) in LuaInstaller.EnumerateInstalled(luaDir))
                    managed[appId] = path;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        return installed.Keys.Union(managed.Keys).Select(appId =>
        {
            installed.TryGetValue(appId, out var game);
            managed.TryGetValue(appId, out string? luaPath);
            var lua = luaPath is null ? null : LuaFileParser.Parse(luaPath, appId);
            return new GameState(appId, game?.Name ?? appId.ToString(), game?.FilesPresent == true,
                Path.GetFileName(luaPath), lua is not null,
                ReadDepots(game?.InstalledDepots, lua, steam.DepotCacheDir), ReadFixes(game),
                (game?.State ?? SteamLibraryService.InstallState.NotStarted).ToString(),
                game?.BytesDownloaded ?? 0, game?.BytesToDownload ?? 0);
        }).OrderByDescending(g => g.LuaImported).ThenBy(g => g.Name).ToArray();
    }

    private static DepotState[] ReadDepots(IReadOnlyDictionary<long, string>? installed, LuaContents? lua,
        string? cache)
    {
        var declared = new HashSet<long>();
        var disabled = new HashSet<long>();
        if (lua is not null)
        {
            declared.UnionWith(lua.Entries.Where(entry => entry.HasKey).Select(entry => entry.Id));
            disabled.UnionWith(lua.DisabledEntries.Where(entry => entry.HasKey).Select(entry => entry.Id));
        }
        var ids = new HashSet<long>(declared);
        ids.UnionWith(disabled);
        if (installed is not null) ids.UnionWith(installed.Keys);
        if (lua is not null)
        {
            ids.UnionWith(lua.ActivePins.Keys);
            ids.UnionWith(lua.CommentedPins.Keys);
        }

        return ids.Order().Select(id =>
        {
            string? installedManifest = installed?.GetValueOrDefault(id);
            string? pin = lua?.ActivePins.GetValueOrDefault(id);
            string? oldPin = lua?.CommentedPins.GetValueOrDefault(id);
            string state = pin is not null ? "Pinned" : disabled.Contains(id) ? "Disabled" :
                oldPin is not null ? "Unpinned" : declared.Contains(id) ? "Declared" : "None";
            string? manifestToCheck = pin ?? installedManifest ?? oldPin;
            string? availability = null;
            if (manifestToCheck is not null)
            {
                availability = "Missing";
                if (cache is not null)
                {
                    string file = Path.Combine(cache, $"{id}_{manifestToCheck}.manifest");
                    if (File.Exists(file))
                        availability = ManifestFile.Matches(file, id, manifestToCheck) ? "Valid" : "Invalid";
                }
            }
            return new DepotState(id, installedManifest, pin ?? oldPin, state, manifestToCheck, availability);
        }).ToArray();
    }

    private static FixState[] ReadFixes(SteamLibraryService.TrackedGame? game)
    {
        if (game is not { FilesPresent: true }) return [];
        var dir = Path.Combine(game.InstallDir, ManifestJobFactory.FixRecordDir);
        try
        {
            if (!Directory.Exists(dir)) return [];
            return Directory.EnumerateFiles(dir, "*.json")
                .Select(ManifestJobFactory.ReadFixRecord)
                .Where(record => record is not null && record.AppId == game.AppId && record.Files is { Count: > 0 })
                .Select(record => new FixState(record!.FixId, record.AppliedAt, record.Files.Count))
                .OrderByDescending(fix => fix.AppliedAt, StringComparer.Ordinal)
                .ToArray();
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    internal static async Task RunAsync()
    {
        using var single = new Mutex(initiallyOwned: false, "LuaToolsGui.StandaloneOverlay", out bool isFirst);
        if (!isFirst || OverlayAutoStart.IsDisabled()) return;
        string scriptPath = Path.Combine(AppContext.BaseDirectory, "Assets", "standalone-overlay.js");
        if (!File.Exists(scriptPath))
        {
            Console.Error.WriteLine("Overlay asset is missing: " + scriptPath);
            return;
        }
        string script = await File.ReadAllTextAsync(scriptPath);
        var steam = new SteamService(new SettingsService(), new LinuxPlatformService());
        var library = new SteamLibraryService(steam);
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        Console.WriteLine("LuaTools Steam overlay service running. Press Ctrl+C to stop.");

        while (!stop.IsCancellationRequested && !OverlayAutoStart.IsDisabled())
        {
            try
            {
                int? port = await FindCdpPortAsync(stop.Token);
                if (port is not null)
                {
                    using var tabs = JsonDocument.Parse(await Http.GetStringAsync(
                        $"http://127.0.0.1:{port}/json/list", stop.Token));
                    var games = ReadGames(steam, library);
                    string expression = script.Replace("__LUATOOLS_GAMES_JSON__",
                        JsonSerializer.Serialize(games), StringComparison.Ordinal);
                    foreach (var tab in tabs.RootElement.EnumerateArray())
                    {
                        if (!tab.TryGetProperty("url", out var url) ||
                            !url.GetString()!.StartsWith("https://store.steampowered.com/", StringComparison.OrdinalIgnoreCase) ||
                            !tab.TryGetProperty("webSocketDebuggerUrl", out var socket)) continue;
                        string? wsUrl = socket.GetString();
                        if (wsUrl is not null) await InjectAsync(wsUrl, expression, stop.Token);
                    }
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception ex) { Console.Error.WriteLine("Overlay scan: " + ex.Message); }
            try { await Task.Delay(TimeSpan.FromSeconds(3), stop.Token); }
            catch (OperationCanceledException) { break; }
        }
    }

    internal static async Task<int?> FindCdpPortAsync(CancellationToken ct)
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".local", "share", "Lumen", "cef_port");
        var ports = new List<int>();
        if (File.Exists(path) && int.TryParse(File.ReadLines(path).FirstOrDefault(), out int preferred) &&
            preferred is >= 1024 and <= 65535) ports.Add(preferred);
        if (!ports.Contains(8080)) ports.Add(8080);
        foreach (int port in ports)
        {
            try
            {
                using var doc = JsonDocument.Parse(await Http.GetStringAsync(
                    $"http://127.0.0.1:{port}/json/list", ct));
                if (doc.RootElement.ValueKind == JsonValueKind.Array) return port;
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException) { }
        }
        return null;
    }

    private static async Task InjectAsync(string socket, string expression, CancellationToken ct)
    {
        using var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri(socket), ct);
        byte[] payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            id = 1,
            method = "Runtime.evaluate",
            @params = new { expression, returnByValue = true },
        }));
        await ws.SendAsync(payload, WebSocketMessageType.Text, true, ct);
        byte[] buffer = new byte[4096];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        while (!timeout.IsCancellationRequested)
        {
            using var message = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(buffer, timeout.Token);
                if (result.MessageType == WebSocketMessageType.Close) return;
                message.Write(buffer, 0, result.Count);
                if (message.Length > 65536) return;
            } while (!result.EndOfMessage);
            using var response = JsonDocument.Parse(message.ToArray());
            if (response.RootElement.TryGetProperty("id", out var id) && id.GetInt32() == 1)
                return;
        }
    }
}
