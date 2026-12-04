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

    internal sealed record GameState(long AppId, string Name, bool SteamFilesPresent,
        bool LuaImported, int PinnedManifests, int ValidPinnedManifests, int FixRecords,
        string SteamInstallState, long BytesDownloaded, long BytesToDownload);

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
            int pins = 0, validPins = 0, fixRecords = 0;
            if (managed.TryGetValue(appId, out var luaPath) &&
                LuaFileParser.Parse(luaPath, appId) is { } lua)
            {
                pins = lua.ActivePins.Count;
                if (steam.DepotCacheDir is { } cache)
                    validPins = lua.ActivePins.Count(pin => ManifestFile.Matches(
                        Path.Combine(cache, $"{pin.Key}_{pin.Value}.manifest"), pin.Key, pin.Value));
            }
            if (game is { FilesPresent: true })
            {
                string dir = Path.Combine(game.InstallDir, ManifestJobFactory.FixRecordDir);
                try
                {
                    if (Directory.Exists(dir))
                        fixRecords = Directory.EnumerateFiles(dir, "*.json").Count(path =>
                            ManifestJobFactory.ReadFixRecord(path) is { } record &&
                            record.AppId == appId && record.Files.Count > 0);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return new GameState(appId, game?.Name ?? appId.ToString(), game?.FilesPresent == true,
                managed.ContainsKey(appId), pins, validPins, fixRecords,
                (game?.State ?? SteamLibraryService.InstallState.NotStarted).ToString(),
                game?.BytesDownloaded ?? 0, game?.BytesToDownload ?? 0);
        }).OrderByDescending(g => g.LuaImported).ThenBy(g => g.Name).ToArray();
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
