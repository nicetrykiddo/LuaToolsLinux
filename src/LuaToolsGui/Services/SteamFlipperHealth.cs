using System.Net.Http;
using System.Text.Json;

namespace LuaToolsGui.Services;

internal enum SteamFlipperHealth
{
    NotRunning,
    ManifestPending,
    InjectionFailed,
    LibraryRefreshUnavailable,
    Ready,
}

/// <summary>Read SteamFlipper's own live status instead of assuming a Lua copy means Steam can show it.</summary>
internal static class SteamFlipperHealthProbe
{
    private static readonly HttpClient Http = AppHttp.Create(TimeSpan.FromSeconds(3),
        new Uri("http://127.0.0.1:1987"));

    public static async Task<SteamFlipperHealth> CheckAsync(long appId, CancellationToken ct = default)
    {
        try
        {
            string manifests = await Http.GetStringAsync("/api/manifests", ct);
            string status = await Http.GetStringAsync("/api/status", ct);
            return Assess(appId, manifests, status);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return SteamFlipperHealth.NotRunning;
        }
    }

    internal static SteamFlipperHealth Assess(long appId, string manifestsJson, string statusJson)
    {
        using var manifests = JsonDocument.Parse(manifestsJson);
        bool loaded = manifests.RootElement.TryGetProperty("manifests", out var list) &&
            list.ValueKind == JsonValueKind.Array && list.EnumerateArray().Any(m =>
                m.TryGetProperty("appid", out var id) && id.ToString() == appId.ToString() &&
                (!m.TryGetProperty("removed", out var removed) || removed.ValueKind != JsonValueKind.True));
        if (!loaded) return SteamFlipperHealth.ManifestPending;

        using var status = JsonDocument.Parse(statusJson);
        if (!status.RootElement.TryGetProperty("rows", out var rows) || rows.ValueKind != JsonValueKind.Array)
            return SteamFlipperHealth.NotRunning;
        string Row(string label)
        {
            foreach (var row in rows.EnumerateArray())
                if (row.TryGetProperty("label", out var name) && name.GetString() == label &&
                    row.TryGetProperty("value", out var value))
                    return value.GetString() ?? "";
            return "";
        }

        string injection = Row("Depot injection");
        if (!injection.Contains("injected", StringComparison.OrdinalIgnoreCase) &&
            !injection.Contains("added live", StringComparison.OrdinalIgnoreCase))
            return SteamFlipperHealth.InjectionFailed;
        string refresh = Row("Live refresh");
        if (refresh.Contains("unavailable", StringComparison.OrdinalIgnoreCase))
            return SteamFlipperHealth.LibraryRefreshUnavailable;
        return SteamFlipperHealth.Ready;
    }
}
