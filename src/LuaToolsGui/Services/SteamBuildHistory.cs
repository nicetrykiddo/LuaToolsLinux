using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace LuaToolsGui.Services;

/// <summary>
/// Read-only, on-demand recent build history from SteamDB's published per-game RSS feed.
/// A Steam Build ID is not a depot manifest ID and MUST NOT be passed to DepotDownloader.
/// SteamDB's feed is cached and incomplete; the full history link remains visible.
/// </summary>
public sealed partial class SteamBuildHistory
{
    public sealed record Build(string Id, string Title, DateTimeOffset? PublishedUtc, string Url)
    {
        public string DateLabel => PublishedUtc is { } date
            ? date.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)
            : "Date unknown";
        public string Description => $"Build {Id} · {DateLabel}" +
            (string.IsNullOrWhiteSpace(Title) ? "" : $" · {Title}");
    }

    internal sealed record Result(Build[] Builds, string? Error)
    {
        public bool Available => Error is null;
    }

    internal const string RecentRecordsMessage = "SteamDB's recent patch feed may omit older records.";

    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<long, (DateTimeOffset At, Result Data)> _cache = new();
    private static readonly TimeSpan SuccessTtl = TimeSpan.FromHours(12);
    private static readonly TimeSpan FailureTtl = TimeSpan.FromMinutes(2);

    internal SteamBuildHistory() : this(AppHttp.Create(TimeSpan.FromSeconds(15))) { }
    internal SteamBuildHistory(HttpClient http) => _http = http;

    internal static string HistoryUrl(long appId) =>
        $"https://steamdb.info/app/{appId}/patchnotes/";

    internal async Task<Result> GetAsync(long appId, CancellationToken ct = default)
    {
        if (appId <= 0 || appId > uint.MaxValue)
            return new([], "Invalid Steam app ID.");
        var now = DateTimeOffset.UtcNow;
        if (_cache.TryGetValue(appId, out var cached) &&
            now - cached.At < (cached.Data.Available ? SuccessTtl : FailureTtl))
            return cached.Data;
        try
        {
            using var res = await _http.GetAsync(
                $"https://steamdb.info/api/PatchnotesRSS/?appid={appId}", ct);
            if (!res.IsSuccessStatusCode)
                return Cache(appId, new([],
                    $"SteamDB's feed is unavailable (HTTP {(int)res.StatusCode}). Open full history in your browser."));

            await using var stream = await res.Content.ReadAsStreamAsync(ct);
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 2_000_000,
                Async = true,
            };
            using var reader = XmlReader.Create(stream, settings);
            XDocument doc = await XDocument.LoadAsync(reader, LoadOptions.None, ct);
            var builds = Parse(doc);
            return Cache(appId, builds.Length == 0
                ? new([], "No build records in the recent SteamDB feed. Open full history in your browser.")
                : new(builds, null));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or XmlException
                                   or IOException or InvalidOperationException)
        {
            return Cache(appId, new([], "Could not read SteamDB's build feed. Open full history in your browser."));
        }
    }

    private Result Cache(long appId, Result result)
    {
        _cache[appId] = (DateTimeOffset.UtcNow, result);
        return result;
    }

    internal static Build[] Parse(XDocument document)
    {
        var unique = new Dictionary<string, Build>(StringComparer.Ordinal);
        foreach (var item in document.Descendants().Where(node => node.Name.LocalName == "item").Take(300))
        {
            string title = Child(item, "title") ?? "";
            string? url = Child(item, "link") ?? Child(item, "guid");
            if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                !uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ||
                !uri.Host.Equals("steamdb.info", StringComparison.OrdinalIgnoreCase))
                continue;
            var match = PatchUrl().Match(uri.AbsolutePath);
            if (!match.Success) continue;
            string id = match.Groups[1].Value;
            if (!ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out ulong number) ||
                number == 0) continue;
            string? pubDate = Child(item, "pubDate");
            DateTimeOffset? published = DateTimeOffset.TryParse(pubDate,
                CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var parsed)
                    ? parsed.ToUniversalTime() : null;
            var build = new Build(id, title.Length <= 160 ? title : title[..160],
                published, $"https://steamdb.info/patchnotes/{id}/");
            if (!unique.TryGetValue(id, out var current) ||
                (current.PublishedUtc is null && published is not null))
                unique[id] = build;
        }
        return unique.Values
            .OrderByDescending(build => build.PublishedUtc)
            .ThenByDescending(build => ulong.Parse(build.Id, CultureInfo.InvariantCulture))
            .Take(100)
            .ToArray();
    }

    private static string? Child(XElement item, string name) =>
        item.Elements().FirstOrDefault(node => node.Name.LocalName == name)?.Value.Trim();

    [GeneratedRegex(@"^/patchnotes/([1-9][0-9]*)/?$", RegexOptions.CultureInvariant)]
    private static partial Regex PatchUrl();
}
