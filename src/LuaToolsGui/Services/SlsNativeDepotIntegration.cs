using System.Globalization;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace LuaToolsGui.Services;

/// <summary>
/// Makes the existing SLSsteam download hook see the depots and decryption keys
/// declared by a LuaTools import. SLSsteam's native Steam client remains the
/// installer; nothing is downloaded or fabricated here. Entries are scoped to
/// their originating app and marked for safe cleanup.
/// </summary>
internal static class SlsNativeDepotIntegration
{
    private static readonly Regex TopLevel = new(
        @"^[A-Za-z_][A-Za-z0-9_-]*:", RegexOptions.CultureInvariant);
    private static readonly Regex HexKey = new(
        @"\A[0-9a-fA-F]{64}\z", RegexOptions.CultureInvariant);
    private static readonly Regex BoolSetting = new(
        @"^DisableUpdates:\s*(yes|true|on|no|false|off)(?:\s*#.*)?$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    internal static bool Sync(long appId, LuaContents lua, string? path = null)
    {
        if (lua.BaseAppId != appId)
            throw new InvalidDataException("Lua base app does not match the SLSsteam registration.");
        return Apply(appId, lua, path);
    }

    internal static bool Remove(long appId, string? path = null) => Apply(appId, null, path);

    /// <summary>Commit a game's Library entry and every depot setting in ONE
    /// validated YAML replacement. Failed depot validation must not leave a
    /// visible Steam game that cannot be downloaded.</summary>
    internal static bool SyncManagedApp(long appId, LuaContents lua, string? path = null)
    {
        if (lua.BaseAppId != appId)
            throw new InvalidDataException("Lua base app does not match its Steam registration.");
        path ??= SlsConfig.ConfigPath;
        if (!File.Exists(path))
            throw new FileNotFoundException("SLSsteam config.yaml is missing.", path);
        return SlsAppRegistration.Change(path, original =>
        {
            string? registered = SlsAppRegistration.RegisterText(appId, original);
            string baseText = registered ?? original;
            return UpdateText(appId, lua, baseText) ?? registered;
        });
    }

    /// <summary>Remove the app and only its tagged depot entries in ONE
    /// transaction. Manual SLSsteam entries are never claimed or erased.</summary>
    internal static bool RemoveManagedApp(long appId, string? path = null)
    {
        if (appId is <= 0 or > uint.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(appId));
        path ??= SlsConfig.ConfigPath;
        if (!File.Exists(path)) return false;
        return SlsAppRegistration.Change(path, original =>
        {
            string? withoutDepots = UpdateText(appId, null, original);
            string baseText = withoutDepots ?? original;
            return SlsAppRegistration.UnregisterManagedText(appId, baseText) ?? withoutDepots;
        });
    }

    internal static string Status(long appId, LuaContents lua, string? path = null)
    {
        path ??= SlsConfig.ConfigPath;
        if (!File.Exists(path)) return "SLSsteam depot config missing.";
        try
        {
            SlsYamlValidation.Validate(File.ReadAllText(path));
            var yaml = new YamlStream();
            yaml.Load(new StringReader(File.ReadAllText(path)));
            var root = (YamlMappingNode)yaml.Documents[0].RootNode;
            bool ContainsList(string name, long id) =>
                root.Children.TryGetValue(new YamlScalarNode(name), out var n) &&
                n is YamlSequenceNode seq && seq.Children.Any(item =>
                    item is YamlScalarNode scalar && scalar.Value == id.ToString(CultureInfo.InvariantCulture));
            string? Value(string section, long id)
            {
                if (!root.Children.TryGetValue(new YamlScalarNode(section), out var n) ||
                    n is not YamlMappingNode map) return null;
                return map.Children.TryGetValue(new YamlScalarNode(id.ToString(CultureInfo.InvariantCulture)),
                    out var value) && value is YamlScalarNode scalar ? scalar.Value : null;
            }
            var active = lua.Entries.Where(e => e.HasKey).ToArray();
            int listed = active.Count(e => ContainsList("AdditionalDepots", e.Id));
            int keyed = active.Count(e => e.Key is not null && Value("DecryptionKeys", e.Id) is { } key &&
                key.Equals(e.Key, StringComparison.OrdinalIgnoreCase));
            int pinned = lua.ActivePins.Count(pair => Value("ManifestIds", pair.Key) == pair.Value);
            bool updatesEnabled = root.Children.TryGetValue(new YamlScalarNode("DisableUpdates"),
                out var flag) && flag is YamlScalarNode value &&
                value.Value?.ToLowerInvariant() is "no" or "false" or "off";
            return $"Native depot plan: {listed}/{active.Length} IDs, " +
                $"{keyed}/{active.Length} matching keys, {pinned}/{lua.ActivePins.Count} manifest pins; " +
                $"Steam updates: {(updatesEnabled ? "enabled" : "DISABLED (set DisableUpdates: no)")}.";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or
            YamlDotNet.Core.YamlException or UnauthorizedAccessException)
        {
            return "SLSsteam depot config cannot be verified: " + ex.Message;
        }
    }

    private static bool Apply(long appId, LuaContents? lua, string? path)
    {
        if (appId is <= 0 or > uint.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(appId));
        path ??= SlsConfig.ConfigPath;
        if (!File.Exists(path)) return false;
        return SlsAppRegistration.Change(path, text => UpdateText(appId, lua, text));
    }

    // This pure operation enables regression tests with no Steam installation.
    internal static string? UpdateText(long appId, LuaContents? lua, string original)
    {
        if (appId is <= 0 or > uint.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(appId));
        SlsYamlValidation.Validate(original);
        var yaml = new YamlStream();
        yaml.Load(new StringReader(original));
        var root = yaml.Documents[0].RootNode as YamlMappingNode ??
            throw new InvalidDataException("SLSsteam config must be a mapping.");
        string end = original.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = original.Replace("\r\n", "\n").Split('\n').ToList();
        string marker = "LuaToolsLinux:" + appId.ToString(CultureInfo.InvariantCulture);
        bool changed = false;

        // Only active, keyed depot IDs may be published. Disabled entries and
        // commented manifest pins must NEVER configure the current Steam build.
        var keys = new SortedDictionary<long, string>();
        var pins = new SortedDictionary<long, string>();
        var tokens = new SortedDictionary<long, string>();
        if (lua is not null)
        {
            foreach (var entry in lua.Entries.Where(e => e.HasKey))
            {
                if (entry.Id is <= 0 or > uint.MaxValue ||
                    entry.Key is null || !HexKey.IsMatch(entry.Key))
                    throw new InvalidDataException("Lua contains an invalid depot key. Refusing to publish it.");
                if (keys.TryGetValue(entry.Id, out var oldKey) &&
                    !oldKey.Equals(entry.Key, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Lua declares conflicting keys for depot " + entry.Id);
                keys[entry.Id] = entry.Key.ToLowerInvariant();
            }
            foreach (var (depot, gid) in lua.ActivePins)
            {
                if (!keys.ContainsKey(depot) || !ulong.TryParse(gid,
                    NumberStyles.None, CultureInfo.InvariantCulture, out ulong parsed) || parsed == 0)
                    throw new InvalidDataException("Lua has an invalid or unkeyed active manifest pin.");
                pins[depot] = parsed.ToString(CultureInfo.InvariantCulture);
            }
            foreach (var (app, value) in lua.AppTokens)
                if (app is > 0 and <= uint.MaxValue && value != 0)
                    tokens[app] = value.ToString(CultureInfo.InvariantCulture);
        }

        // Removal is permitted only for exact entries tagged with THIS app ID.
        // Keep other games, user-owned entries, and entire unrelated YAML blocks.
        foreach (var section in new[] { "AdditionalDepots", "DecryptionKeys", "ManifestIds", "AppTokens" })
        {
            var wanted = section switch
            {
                "AdditionalDepots" => keys.ToDictionary(pair => pair.Key, pair => ""),
                "DecryptionKeys" => keys.ToDictionary(pair => pair.Key, pair => pair.Value),
                "ManifestIds" => pins.ToDictionary(pair => pair.Key, pair => pair.Value),
                _ => tokens.ToDictionary(pair => pair.Key, pair => pair.Value),
            };
            bool isList = section == "AdditionalDepots";
            string headerName = section + ":";
            int head = lines.FindIndex(l => l.StartsWith(headerName, StringComparison.Ordinal) &&
                (l.Length == headerName.Length || char.IsWhiteSpace(l[headerName.Length]) ||
                 l[headerName.Length] is '[' or '{'));
            if (head < 0 && wanted.Count == 0) continue;
            if (head < 0)
            {
                if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
                lines.Add(headerName);
                head = lines.Count - 1;
                changed = true;
            }
            string header = lines[head].Trim();
            bool emptyInline = header == headerName + (isList ? " []" : " {}");
            if (emptyInline) { lines[head] = headerName; changed = true; }
            else if (header != headerName && !Regex.IsMatch(header,
                "^" + Regex.Escape(headerName) + @"\s*(?:#.*)?$"))
                throw new InvalidDataException("Unsupported inline " + section + " configuration. No depot changes were written.");

            int endIndex = head + 1;
            while (endIndex < lines.Count && !TopLevel.IsMatch(lines[endIndex]))
                endIndex++;
            for (int j = endIndex - 1; j > head; j--)
            {
                if (!lines[j].Contains("# " + marker, StringComparison.Ordinal))
                    continue;
                // Only remove exact entries we wrote, not a similar user comment.
                bool ours = isList
                    ? Regex.IsMatch(lines[j], @"^\s*-\s*\d+\s+#\s+" +
                        Regex.Escape(marker) + @"\s*$")
                    : Regex.IsMatch(lines[j], @"^\s*\d+:\s*[^#]+#\s+" +
                        Regex.Escape(marker) + @"\s*$");
                if (ours) { lines.RemoveAt(j); changed = true; }
            }

            // Reparse the remaining block. If an entry is external, preserve it:
            // an imported game cannot silently overwrite another app's depot key.
            string interim = string.Join("\n", lines).TrimEnd('\n') + "\n";
            var current = new YamlStream();
            SlsYamlValidation.Validate(interim);
            current.Load(new StringReader(interim));
            var mapping = (YamlMappingNode)current.Documents[0].RootNode;
            var existing = new HashSet<long>();
            if (mapping.Children.TryGetValue(new YamlScalarNode(section), out var node))
            {
                if (isList && node is YamlSequenceNode sequence)
                {
                    foreach (var item in sequence.Children.OfType<YamlScalarNode>())
                        if (long.TryParse(item.Value, out long id)) existing.Add(id);
                }
                else if (!isList && node is YamlMappingNode map)
                {
                    foreach (var item in map.Children.Keys.OfType<YamlScalarNode>())
                        if (long.TryParse(item.Value, out long id)) existing.Add(id);
                }
            }

            if (wanted.Count == 0) continue;
            endIndex = head + 1;
            while (endIndex < lines.Count && !TopLevel.IsMatch(lines[endIndex]))
                endIndex++;
            if (endIndex == lines.Count)
                while (endIndex > head + 1 && lines[endIndex - 1].Length == 0)
                    endIndex--;

            foreach (var (id, value) in wanted)
            {
                if (existing.Contains(id)) continue; // external/manual entry wins
                string line = isList
                    ? "  - " + id + " # " + marker
                    : "  " + id + ": " + (section == "DecryptionKeys" ? "\"" + value + "\"" : value) +
                      " # " + marker;
                lines.Insert(endIndex++, line);
                changed = true;
            }
        }

        if (lua is not null)
        {
            // Upstream SLSsteam defaults DisableUpdates to YES and suppresses
            // GetUpdateInfo for AdditionalApps, which yields zero-depot installs.
            // Native Steam downloads require NO. This is a global SLSsteam
            // option, not a per-game flag; users can revert via backup.
            int index = lines.FindIndex(line => BoolSetting.IsMatch(line));
            if (index < 0)
            {
                int at = lines.Count;
                if (at > 0 && lines[^1].Length == 0) at--;
                lines.Insert(at, "DisableUpdates: no # LuaToolsLinux native Steam downloads");
                changed = true;
            }
            else
            {
                var match = BoolSetting.Match(lines[index]);
                if (match.Groups[1].Value is "yes" or "true" or "on" or "YES" or "TRUE" or "ON")
                {
                    lines[index] = "DisableUpdates: no # LuaToolsLinux native Steam downloads";
                    changed = true;
                }
            }
        }

        if (!changed) return null;
        string updated = string.Join(end, lines).TrimEnd('\r', '\n') + end;
        SlsYamlValidation.Validate(updated);
        return updated == original ? null : updated;
    }
}
