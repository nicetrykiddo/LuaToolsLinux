using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace LuaToolsGui.Services;

/// <summary>Read-only Steam library check for slsteam-moon's 64-bit client.</summary>
internal static class SlsSteamHealthProbe
{
    private static readonly HttpClient Http = AppHttp.Create(TimeSpan.FromSeconds(4));

    internal static async Task<SteamFlipperHealth> CheckAsync(long appId, CancellationToken ct = default)
    {
        if (appId <= 0 || appId > uint.MaxValue) return SteamFlipperHealth.InjectionFailed;
        if (!SteamService.IsSteamRunning()) return SteamFlipperHealth.NotRunning;
        try
        {
            int? port = await StandaloneOverlay.FindCdpPortAsync(ct);
            if (port is null) return SteamFlipperHealth.ManifestPending;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(6));
            using var tabs = JsonDocument.Parse(await Http.GetStringAsync(
                $"http://127.0.0.1:{port}/json/list", timeout.Token));
            var context = tabs.RootElement.EnumerateArray().FirstOrDefault(tab =>
                tab.TryGetProperty("title", out var title) && title.GetString() == "SharedJSContext");
            if (context.ValueKind == JsonValueKind.Undefined ||
                !context.TryGetProperty("webSocketDebuggerUrl", out var target))
                return SteamFlipperHealth.ManifestPending;
            if (!Uri.TryCreate(target.GetString(), UriKind.Absolute, out var socket) ||
                socket.Scheme != "ws" || !socket.IsLoopback || socket.Port != port ||
                !socket.AbsolutePath.StartsWith("/devtools/page/", StringComparison.Ordinal))
                return SteamFlipperHealth.ManifestPending;

            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(socket, timeout.Token);
            string expression = $"(async()=>JSON.stringify({{sub:await SteamClient.Apps.GetIsSubscribedApp({appId}),overview:!!appStore.GetAppOverviewByAppID({appId})}}))()";
            byte[] request = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                id = 1, method = "Runtime.evaluate",
                @params = new { expression, returnByValue = true, awaitPromise = true },
            }));
            await ws.SendAsync(request, WebSocketMessageType.Text, true, timeout.Token);
            using var response = new MemoryStream();
            var buffer = new byte[8192];
            WebSocketReceiveResult frame;
            do
            {
                frame = await ws.ReceiveAsync(buffer, timeout.Token);
                if (frame.MessageType == WebSocketMessageType.Close)
                    return SteamFlipperHealth.ManifestPending;
                response.Write(buffer, 0, frame.Count);
                if (response.Length > 65536) return SteamFlipperHealth.InjectionFailed;
            } while (!frame.EndOfMessage);
            using var reply = JsonDocument.Parse(response.ToArray());
            if (!reply.RootElement.TryGetProperty("result", out var outer) ||
                !outer.TryGetProperty("result", out var inner) ||
                !inner.TryGetProperty("value", out var value) ||
                value.ValueKind != JsonValueKind.String)
                return SteamFlipperHealth.ManifestPending;
            using var state = JsonDocument.Parse(value.GetString() ?? "{}");
            bool subscribed = state.RootElement.TryGetProperty("sub", out var sub) && sub.ValueKind == JsonValueKind.True;
            bool visible = state.RootElement.TryGetProperty("overview", out var overview) &&
                           overview.ValueKind == JsonValueKind.True;
            return subscribed && visible ? SteamFlipperHealth.Ready : SteamFlipperHealth.ManifestPending;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return SteamFlipperHealth.InjectionFailed; }
    }
}
