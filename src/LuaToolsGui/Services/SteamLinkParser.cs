using System.Globalization;
using System.Text.RegularExpressions;

namespace LuaToolsGui.Services;

/// <summary>
/// Extract a Steam application ID from a dropped browser URL or Steam protocol link.
/// Only trusted hosts and exact /app/{id} paths qualify. A link inside an unrelated
/// URL's query string must never turn into an accidental game import.
/// </summary>
public static partial class SteamLinkParser
{
    // A rungameid can encode a non-Steam shortcut's composite 64-bit identifier.
    private const long MaxAppId = 2_000_000_000;

    // Scan URLs in *text order*, not provider order. Selections can include links to
    // different games, and picking SteamDB before the first Store link is surprising.
    [GeneratedRegex(@"(?<![\p{L}\p{N}@/])(?:https?://|steam://)[^\s<>""']+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlCandidates();

    public static long? AppIdFrom(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        foreach (Match candidate in UrlCandidates().Matches(text))
        {
            // Dragged Markdown links and copied sentences can include punctuation.
            string raw = candidate.Value.TrimEnd('.', ',', ';', ')', ']', '}', '!', '?');
            if (!Uri.TryCreate(raw, UriKind.Absolute, out Uri? uri))
                continue;

            string[] segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            string? id = null;
            if (uri.Scheme.Equals("steam", StringComparison.OrdinalIgnoreCase))
            {
                if (uri.Host is "store" or "install" or "run" or "rungameid" && segments.Length >= 1)
                    id = segments[0];
            }
            else if (uri.Scheme is "http" or "https")
            {
                string host = uri.Host.ToLowerInvariant();
                if (host is "steamdb.info" or "www.steamdb.info" or
                    "store.steampowered.com" or "steamcommunity.com" or "www.steamcommunity.com")
                {
                    if (segments.Length >= 2 && segments[0].Equals("app", StringComparison.OrdinalIgnoreCase))
                        id = segments[1];
                    else if (host == "store.steampowered.com" && segments.Length >= 3 &&
                             segments[0].Equals("agecheck", StringComparison.OrdinalIgnoreCase) &&
                             segments[1].Equals("app", StringComparison.OrdinalIgnoreCase))
                        id = segments[2];
                }
            }

            if (id is not null && id.Length > 0 && id.All(char.IsAsciiDigit) &&
                long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out long appId) &&
                appId > 0 && appId < MaxAppId)
                return appId;
        }
        return null;
    }
}
