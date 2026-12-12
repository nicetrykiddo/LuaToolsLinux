using System.Net;
using System.Text.Json;

namespace LuaToolsGui.Services;

/// <summary>Read-only release metadata. Installed packages remain owned by the package manager.</summary>
internal static class ReleaseCheck
{
    private const string Repository = "nicetrykiddo/LuaToolsLinux";
    internal const string ReleasesPage = "https://github.com/" + Repository + "/releases";

    internal static async Task<string> CheckAsync(CancellationToken ct, string channel = "Stable")
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LuaToolsLinux-release-check/1.0");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        string endpoint = channel == "Beta" ? "/releases?per_page=20" : "/releases/latest";
        using var response = await http.GetAsync("https://api.github.com/repos/" + Repository + endpoint, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return "No public stable release was found. Update through your package manager.";
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
        string? tag = json.RootElement.ValueKind == JsonValueKind.Array
            ? json.RootElement.EnumerateArray()
                .Where(item => !item.GetProperty("draft").GetBoolean())
                .Select(item => item.GetProperty("tag_name").GetString())
                .Where(item => PortableReleaseUpdate.VersionFromTag(item) is not null)
                .OrderByDescending(item => PortableReleaseUpdate.VersionFromTag(item))
                .FirstOrDefault()
            : json.RootElement.TryGetProperty("tag_name", out var value) ? value.GetString() : null;
        return Describe(tag, typeof(Program).Assembly.GetName().Version ?? new Version(0, 0, 0));
    }

    internal static string Describe(string? tag, Version current)
    {
        if (string.IsNullOrWhiteSpace(tag) || !Version.TryParse(tag.TrimStart('v', 'V').Split('-')[0], out var version))
            return "Release metadata has an unsupported version. Check the release page.";
        var installed = new Version(current.Major, current.Minor, Math.Max(0, current.Build), Math.Max(0, current.Revision));
        var available = new Version(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
        if (available > installed) return $"Update available: {tag}. Use your package manager or the official release page.";
        return $"Installed version is not older than published release {tag}. Git package revisions are not compared.";
    }
}
