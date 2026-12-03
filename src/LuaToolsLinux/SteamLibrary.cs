using System.Text.RegularExpressions;

namespace LuaToolsLinux;

internal sealed record InstalledGame(string AppId, string Name, string LibraryPath);
internal sealed record LibrarySnapshot(IReadOnlyList<InstalledGame> Games, IReadOnlyList<string> Warnings);

internal static class SteamLibrary
{
    private static readonly Regex Pair = new(
        """^\s*"(?<key>[^"]+)"[ \t]+"(?<value>(?:\\.|[^"\\])*)"[\t ]*\r?$""",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static bool IsSteamRoot(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        Directory.Exists(path) &&
        File.Exists(Path.Combine(path, "steam.sh")) &&
        Directory.Exists(Path.Combine(path, "steamapps"));

    public static string? Discover()
    {
        var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrWhiteSpace(data)) data = Path.Combine(Home, ".local", "share");
        string[] candidates =
        {
            Path.Combine(data, "Steam"),
            Path.Combine(Home, ".steam", "root"),
            Path.Combine(Home, ".steam", "steam"),
            Path.Combine(Home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"),
            Path.Combine(Home, ".var", "app", "com.valvesoftware.Steam", "data", "Steam")
        };
        return candidates.FirstOrDefault(IsSteamRoot);
    }

    private static IEnumerable<(string Key, string Value)> ReadPairs(string file)
    {
        foreach (Match match in Pair.Matches(File.ReadAllText(file)))
        {
            var value = match.Groups["value"].Value.Replace("\\\"", "\"").Replace("\\\\", "\\");
            yield return (match.Groups["key"].Value, value);
        }
    }

    public static LibrarySnapshot ReadInstalled(string root)
    {
        var warnings = new List<string>();
        var games = new List<InstalledGame>();
        var libraries = new HashSet<string>(StringComparer.Ordinal) { root };

        var index = Path.Combine(root, "steamapps", "libraryfolders.vdf");
        if (File.Exists(index))
        {
            try
            {
                foreach (var (key, value) in ReadPairs(index))
                    if (key == "path" && Path.IsPathRooted(value))
                        libraries.Add(value);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warnings.Add($"Cannot read libraryfolders.vdf: {ex.Message}");
            }
        }

        foreach (var library in libraries)
        {
            var steamapps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(steamapps))
            {
                warnings.Add($"Library unavailable: {library}");
                continue;
            }
            try
            {
                foreach (var manifest in Directory.EnumerateFiles(steamapps, "appmanifest_*.acf"))
                {
                    try
                    {
                        var pairs = ReadPairs(manifest).ToArray();
                        string? id = pairs.FirstOrDefault(p => p.Key == "appid").Value;
                        string? name = pairs.FirstOrDefault(p => p.Key == "name").Value;
                        string? install = pairs.FirstOrDefault(p => p.Key == "installdir").Value;
                        if (string.IsNullOrEmpty(id) || !id.All(char.IsAsciiDigit) ||
                            string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(install) ||
                            install != Path.GetFileName(install) || install is "." or ".." ||
                            !Directory.Exists(Path.Combine(steamapps, "common", install)))
                            continue;
                        games.Add(new InstalledGame(id, name, library));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        warnings.Add($"Cannot read {Path.GetFileName(manifest)}: {ex.Message}");
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warnings.Add($"Cannot list {steamapps}: {ex.Message}");
            }
        }

        return new LibrarySnapshot(
            games.DistinctBy(g => g.AppId).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToArray(),
            warnings);
    }
}
