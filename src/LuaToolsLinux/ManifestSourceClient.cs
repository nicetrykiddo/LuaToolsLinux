using System.Net.Http.Headers;
using System.Text.Json;

namespace LuaToolsLinux;

internal sealed class ManifestSourceClient(AuthSession session) : IDisposable
{
    private const string Backend = "http://167.235.229.108";
    private const string BackendAgent = "secretgoonpoon";
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(7) };

    public async Task<IReadOnlyDictionary<string, string>> CheckSourcesAsync(string appId, CancellationToken ct = default)
    {
        if (!SteamLibrary.IsAppId(appId)) throw new ArgumentException("Invalid app ID.");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Backend}/check_apis?appid={appId}");
        request.Headers.TryAddWithoutValidation("User-Agent", BackendAgent);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        if (json.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Unexpected manifest source response.");
        var statuses = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var prop in json.RootElement.EnumerateObject())
        {
            if (prop.Name.Length is > 0 and < 80 && prop.Value.ValueKind == JsonValueKind.String)
                statuses[prop.Name] = prop.Value.GetString() ?? "unknown";
        }
        return statuses;
    }

    public async Task<string> DownloadAsync(string appId, string source, CancellationToken ct = default)
    {
        if (!SteamLibrary.IsAppId(appId) || string.IsNullOrWhiteSpace(source) || source.Length > 80)
            throw new ArgumentException("Invalid source selection.");
        string token = await session.ValidTokenAsync(ct);
        string url = $"{AuthSession.Api}/api/manifest/download?appid={appId}&source={Uri.EscapeDataString(source)}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            string serverMessage = await response.Content.ReadAsStringAsync(ct);
            if (serverMessage.Length > 256) serverMessage = serverMessage[..256];
            throw new HttpRequestException($"Download rejected (HTTP {(int)response.StatusCode}): {serverMessage}");
        }
        const long max = 2L * 1024 * 1024 * 1024;
        if (response.Content.Headers.ContentLength > max)
            throw new InvalidDataException("Download is larger than 2 GiB.");
        var output = Path.Combine(Path.GetTempPath(), "luatools-source-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            await using var content = await response.Content.ReadAsStreamAsync(ct);
            await using (var stream = new FileStream(output, new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.Write,
                Share = FileShare.None, BufferSize = 128 * 1024,
                Options = FileOptions.Asynchronous,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            }))
            {
                var buffer = new byte[128 * 1024];
                long count = 0;
                while (true)
                {
                    var read = await content.ReadAsync(buffer, ct);
                    if (read == 0) break;
                    count += read;
                    if (count > max) throw new InvalidDataException("Download exceeded 2 GiB.");
                    await stream.WriteAsync(buffer.AsMemory(0, read), ct);
                }
                await stream.FlushAsync(ct);
            }
            return output;
        }
        catch
        {
            if (File.Exists(output)) File.Delete(output);
            throw;
        }
    }

    public void Dispose() => http.Dispose();
}
