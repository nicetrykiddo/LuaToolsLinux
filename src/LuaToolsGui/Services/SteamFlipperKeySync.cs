using System.Text;
using System.Text.RegularExpressions;

namespace LuaToolsGui.Services;

internal sealed record KeySyncResult(int Added, int AlreadyPresent, string? Error, string? Backup)
{
    public bool Success => Error is null;
}

internal static class SteamFlipperKeySync
{
    private static bool IsAppId(string? value) => long.TryParse(value, out long id) && id > 0;
    private static bool IsSteamRoot(string path) => Directory.Exists(path) &&
        (File.Exists(Path.Combine(path, "steam.sh")) || File.Exists(Path.Combine(path, "steam")));

    private static readonly Regex KeyLine = new(
        """^\s*addappid\s*\(\s*(?<id>\d+)\s*,\s*1\s*,\s*"(?<key>[0-9a-fA-F]{64})"\s*\)""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private sealed record Token(string Value, int Begin, int End, bool Brace);

    private static IEnumerable<Token> Tokens(string input)
    {
        for (int i = 0; i < input.Length;)
        {
            if (char.IsWhiteSpace(input[i])) { i++; continue; }
            if (input[i] == '/' && i + 1 < input.Length && input[i + 1] == '/')
            {
                while (i < input.Length && input[i] != '\n') i++;
                continue;
            }
            int start = i;
            if (input[i] is '{' or '}')
            {
                yield return new(input[i].ToString(), i, ++i, true);
                continue;
            }
            if (input[i] == '"')
            {
                i++;
                var decoded = new StringBuilder();
                bool complete = false;
                while (i < input.Length)
                {
                    char c = input[i++];
                    if (c == '"') { complete = true; break; }
                    if (c == '\\' && i < input.Length && input[i] is '\\' or '"') c = input[i++];
                    decoded.Append(c);
                }
                if (!complete) throw new InvalidDataException("Unterminated VDF string.");
                yield return new(decoded.ToString(), start, i, false);
                continue;
            }
            while (i < input.Length && !char.IsWhiteSpace(input[i]) && input[i] is not ('{' or '}')) i++;
            yield return new(input[start..i], start, i, false);
        }
    }

    private static (int Start, int Close)? FindBlock(string text, string name)
    {
        var tokens = Tokens(text).ToArray();
        for (int i = 0; i + 1 < tokens.Length; i++)
        {
            if (tokens[i].Brace || tokens[i + 1].Value != "{" ||
                !tokens[i].Value.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            int depth = 1;
            for (int j = i + 2; j < tokens.Length; j++)
            {
                if (tokens[j].Value == "{") depth++;
                if (tokens[j].Value == "}") depth--;
                if (depth == 0) return (tokens[i].Begin, tokens[j].Begin);
            }
            throw new InvalidDataException("Unclosed VDF block.");
        }
        return null;
    }

    private static Dictionary<string, string> ReadKeys(string steam)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var folder = Path.Combine(steam, "config", "stplug-in");
        if (!Directory.Exists(folder)) return result;
        foreach (var file in Directory.EnumerateFiles(folder, "*.lua"))
        {
            if (!IsAppId(Path.GetFileNameWithoutExtension(file))) continue;
            foreach (var line in File.ReadLines(file))
            {
                var found = KeyLine.Match(line);
                if (!found.Success || !IsAppId(found.Groups["id"].Value)) continue;
                string id = found.Groups["id"].Value;
                string key = found.Groups["key"].Value.ToLowerInvariant();
                if (result.TryGetValue(id, out var existing) && existing != key)
                    throw new InvalidDataException("Conflicting keys in imported Lua files for depot " + id);
                result[id] = key;
            }
        }
        return result;
    }

    public static KeySyncResult Sync(string steam, bool preview = true, Func<bool>? steamRunning = null)
    {
        if (!IsSteamRoot(steam)) return new(0, 0, "Steam installation not found.", null);
        try
        {
            var keys = ReadKeys(steam);
            var config = Path.Combine(steam, "config", "config.vdf");
            if (!File.Exists(config)) return new(0, 0, "config/config.vdf was not found.", null);
            byte[] input = File.ReadAllBytes(config);
            if (input.Length > 16 * 1024 * 1024)
                return new(0, 0, "config.vdf exceeds the safe size limit.", null);
            var original = Encoding.Latin1.GetString(input);
            var section = FindBlock(original, "depots");
            var parent = section is null ? FindBlock(original, "InstallConfigStore") : null;
            if (section is null && parent is null)
                return new(0, 0, "InstallConfigStore was not found in config.vdf; no changes made.", null);
            var subtree = section is null ? null :
                Vdf.Parse(original[section.Value.Start..(section.Value.Close + 1)]).Get("depots");
            if (section is not null && subtree is null)
                return new(0, 0, "Unable to parse the depots block.", null);
            int already = 0;
            var missing = new List<KeyValuePair<string, string>>();
            foreach (var (id, key) in keys)
            {
                var present = subtree?.Get(id)?.Text("DecryptionKey");
                if (present is null) missing.Add(new(id, key));
                else if (string.Equals(present, key, StringComparison.OrdinalIgnoreCase)) already++;
                else return new(0, already, "An existing key conflicts for depot " + id + "; nothing changed.", null);
            }
            if (missing.Count == 0) return new(0, already, null, null);
            if (preview) return new(missing.Count, already, null, null);
            if ((steamRunning ?? SteamService.IsSteamRunning)())
                return new(0, already, "Close Steam before updating config.vdf to prevent Steam from overwriting the changes.", null);
            string newline = original.Contains("\r\n") ? "\r\n" : "\n";
            var inserted = new StringBuilder();
            foreach (var (id, key) in missing)
            {
                inserted.Append(newline).Append("\t\t\"").Append(id).Append("\"").Append(newline)
                    .Append("\t\t{").Append(newline).Append("\t\t\t\"DecryptionKey\"\t\"")
                    .Append(key).Append("\"").Append(newline).Append("\t\t}");
            }
            inserted.Append(newline);
            string modified;
            if (section is { } existing)
                modified = original.Insert(existing.Close, inserted.ToString());
            else
                modified = original.Insert(parent!.Value.Close,
                    newline + "\t\"depots\"" + newline + "\t{" + inserted + "\t}" + newline);
            var backup = config + ".luatools-backup-" + DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss") +
                "-" + Guid.NewGuid().ToString("N")[..8];
            File.Copy(config, backup, overwrite: false);
            using var bytes = new MemoryStream(Encoding.Latin1.GetBytes(modified));
            SafeFiles.WriteReplace(bytes, config, 16 * 1024 * 1024);
            return new(missing.Count, already, null, backup);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            return new(0, 0, ex.Message, null);
        }
    }
}
