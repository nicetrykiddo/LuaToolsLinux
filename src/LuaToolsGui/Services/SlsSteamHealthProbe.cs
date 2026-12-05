using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace LuaToolsGui.Services;

/// <summary>
/// Read-only Steam client query. A Lua file or a game in the UI is not evidence that
/// the signed-in Steam account has an active license for that App ID.
/// </summary>
internal static class SlsSteamHealthProbe
{
    private static readonly HttpClient Http = AppHttp.Create(TimeSpan.FromSeconds(4));

    internal static async Task<SteamFlipperHealth> CheckAsync(long appId, CancellationToken ct = default)
    {
        if (appId <= 0 || appId > uint.MaxValue) return SteamFlipperHealth.InjectionFailed;
        if (!SteamService.IsSteamRunning()) return SteamFlipperHealth.NotRunning;
        try
        {
            var (_, visible) = await ProbeAsync(appId, ct);
            return IntegrationStatus(visible);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return SteamFlipperHealth.InjectionFailed; }
    }

    // A game present in Steam's Library is an integration success even when Steam's
    // regular subscription probe disagrees with a custom installer.
    internal static SteamFlipperHealth IntegrationStatus(bool? visible) =>
        visible == true ? SteamFlipperHealth.Ready : SteamFlipperHealth.ManifestPending;

    /// <summary>
    /// true = Steam reports an active subscription, false = Steam explicitly denied it,
    /// null = Steam's internal API or browser debug context could not be verified.
    /// </summary>
    internal static async Task<bool?> GetSubscriptionAsync(long appId, CancellationToken ct = default)
    {
        if (appId <= 0 || appId > uint.MaxValue || !SteamService.IsSteamRunning()) return null;
        try
        {
            var (subscribed, _) = await ProbeAsync(appId, ct);
            return subscribed;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return null; }
    }

    internal static (bool? Subscribed, bool? Visible) ReadSubscriptionResponse(JsonElement root)
    {
        if (!root.TryGetProperty("result", out var outer) ||
            !outer.TryGetProperty("result", out var inner) ||
            !inner.TryGetProperty("value", out var value) ||
            value.ValueKind != JsonValueKind.String)
            return (null, null);
        using var json = JsonDocument.Parse(value.GetString() ?? "{}");
        var state = json.RootElement;
        bool? subscribed = state.TryGetProperty("sub", out var sub) && sub.ValueKind is
            JsonValueKind.True or JsonValueKind.False ? sub.GetBoolean() : null;
        bool? visible = state.TryGetProperty("overview", out var overview) && overview.ValueKind is
            JsonValueKind.True or JsonValueKind.False ? overview.GetBoolean() : null;
        return (subscribed, visible);
    }

    private static async Task<(bool? Subscribed, bool? Visible)> ProbeAsync(long appId, CancellationToken ct)
    {
        int? port = await StandaloneOverlay.FindCdpPortAsync(ct);
        if (port is null) return (null, null);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        using var tabs = JsonDocument.Parse(await Http.GetStringAsync(
            $"http://127.0.0.1:{port}/json/list", timeout.Token));
        if (tabs.RootElement.ValueKind != JsonValueKind.Array) return (null, null);
        var context = tabs.RootElement.EnumerateArray().FirstOrDefault(tab =>
            tab.TryGetProperty("title", out var title) && title.GetString() == "SharedJSContext");
        if (context.ValueKind == JsonValueKind.Undefined ||
            !context.TryGetProperty("webSocketDebuggerUrl", out var target))
            return (null, null);
        if (!Uri.TryCreate(target.GetString(), UriKind.Absolute, out var socket) ||
            socket.Scheme != "ws" || !socket.IsLoopback || socket.Port != port ||
            !socket.AbsolutePath.StartsWith("/devtools/page/", StringComparison.Ordinal))
            return (null, null);

        using var ws = new ClientWebSocket();
        await ws.ConnectAsync(socket, timeout.Token);
        string expression =
            $"(async()=>JSON.stringify({{sub:await SteamClient.Apps.GetIsSubscribedApp({appId})," +
            $"overview:!!appStore.GetAppOverviewByAppID({appId})}}))()";
        byte[] request = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            id = 1, method = "Runtime.evaluate",
            @params = new { expression, returnByValue = true, awaitPromise = true },
        }));
        await ws.SendAsync(request, WebSocketMessageType.Text, true, timeout.Token);

        // CDP can emit unrelated events before our response. Read until request id 1.
        var buffer = new byte[8192];
        for (int message = 0; message < 12; message++)
        {
            using var response = new MemoryStream();
            WebSocketReceiveResult frame;
            do
            {
                frame = await ws.ReceiveAsync(buffer, timeout.Token);
                if (frame.MessageType == WebSocketMessageType.Close)
                    return (null, null);
                response.Write(buffer, 0, frame.Count);
                if (response.Length > 65536) return (null, null);
            } while (!frame.EndOfMessage);
            using var reply = JsonDocument.Parse(response.ToArray());
            if (reply.RootElement.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number &&
                id.GetInt32() == 1)
                return ReadSubscriptionResponse(reply.RootElement);
        }
        return (null, null);
    }
}
