using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LuaToolsLinux;

internal sealed class FixCatalog
{
    [JsonPropertyName("games")] public List<FixGame> Games { get; set; } = [];
}

internal sealed class FixGame
{
    [JsonPropertyName("appid")] public string AppId { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("fixCount")] public int FixCount { get; set; }
}

internal sealed class FixDetails
{
    [JsonPropertyName("appid")] public string AppId { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("fixes")] public List<FixItem> Fixes { get; set; } = [];
}

internal sealed class FixItem
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("hasManifest")] public bool HasManifest { get; set; }
    [JsonPropertyName("hasFix")] public bool HasFix { get; set; }
    [JsonPropertyName("manifestFilename")] public string? ManifestFilename { get; set; }
    [JsonPropertyName("fixFilename")] public string? FixFilename { get; set; }
}

internal sealed class FixesClient(AuthSession session) : IDisposable
{
    private const long MaxFileBytes = 4L * 1024 * 1024 * 1024;
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(8) };
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public async Task<IReadOnlyList<FixGame>> GetCatalogAsync(CancellationToken ct = default)
    {
        using var response = await http.GetAsync(AuthSession.Api + "/api/denuvo/listings", ct);
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        var result = await JsonSerializer.DeserializeAsync<FixCatalog>(stream, JsonOptions, ct);
        return result?.Games?.Where(g => SteamLibrary.IsAppId(g.AppId)).ToArray() ?? [];
    }

    public async Task<FixDetails?> GetFixesAsync(string appId, CancellationToken ct = default)
    {
        if (!SteamLibrary.IsAppId(appId)) throw new ArgumentException("Invalid app ID.");
        using var response = await http.GetAsync(AuthSession.Api + "/api/denuvo/fixes?appid=" + appId, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        var result = await JsonSerializer.DeserializeAsync<FixDetails>(stream, JsonOptions, ct);
        if (result?.AppId != appId)
            throw new InvalidDataException("Fix details have a mismatched app ID.");
        return result;
    }

    public async Task<string> DownloadAsync(string fixId, string slot, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(fixId) || fixId.Length > 160 || slot is not ("manifest" or "fix"))
            throw new ArgumentException("Invalid fix or download slot.");
        using var request = new HttpRequestMessage(HttpMethod.Get,
            AuthSession.Api + "/api/denuvo/download?fix=" + Uri.EscapeDataString(fixId) +
            "&slot=" + Uri.EscapeDataString(slot));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await session.ValidTokenAsync(ct));
        using var gate = await http.SendAsync(request, ct);
        if (!gate.IsSuccessStatusCode)
            throw new HttpRequestException("Fix download was denied (HTTP " + (int)gate.StatusCode + ").");
        using var payload = JsonDocument.Parse(await gate.Content.ReadAsStringAsync(ct));
        if (!payload.RootElement.TryGetProperty("url", out var value) ||
            !Uri.TryCreate(value.GetString(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("Fix service did not return a valid HTTPS download URL.");
        using var downloadRequest = new HttpRequestMessage(HttpMethod.Get, uri);
        using var response = await http.SendAsync(downloadRequest, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxFileBytes)
            throw new InvalidDataException("Fix download exceeds the 4 GiB limit.");
        var staged = Path.Combine(Path.GetTempPath(), "luatools-fix-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            await using var source = await response.Content.ReadAsStreamAsync(ct);
            await using (var output = new FileStream(staged, new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.Write,
                Share = FileShare.None, BufferSize = 128 * 1024,
                Options = FileOptions.Asynchronous,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            }))
            {
                byte[] buffer = new byte[128 * 1024];
                long total = 0;
                while (true)
                {
                    int count = await source.ReadAsync(buffer, ct);
                    if (count == 0) break;
                    total = checked(total + count);
                    if (total > MaxFileBytes)
                        throw new InvalidDataException("Fix download exceeds the 4 GiB limit.");
                    await output.WriteAsync(buffer.AsMemory(0, count), ct);
                }
                await output.FlushAsync(ct);
            }
            return staged;
        }
        catch
        {
            if (File.Exists(staged)) File.Delete(staged);
            throw;
        }
    }

    public void Dispose() => http.Dispose();
}
