using System.Text.RegularExpressions;

namespace LuaToolsGui.Services;

internal static class SlsGameRegistration
{
    internal sealed record Prepared(string Text, int DepotCount, int DlcCount, int ManifestCount)
    {
        public bool ConfigChanged { get; init; }
        public bool RequiresPluginRestart { get; init; }
    }

    internal sealed class ManifestConflictException(long depotId)
        : IOException($"Existing ManifestIds value for {depotId} conflicts with the selected version.")
    {
        public long DepotId { get; } = depotId;
    }

    internal static Prepared Prepare(string original, long appId, LuaContents lua,
        IReadOnlySet<long>? ownDepots = null)
    {
        original = SlsYamlValidation.NormalizeKnownListIndentation(original);
        SlsYamlValidation.Validate(original);
        if (appId is <= 0 or > uint.MaxValue || lua.BaseAppId != appId)
            throw new InvalidDataException("The imported Lua does not match this Steam App ID.");

        var entries = lua.Entries.Where(entry => entry.Id > 0 && entry.Id <= uint.MaxValue).ToArray();
        var keyed = entries.Where(entry => entry.HasKey).ToArray();
        if (keyed.Length == 0)
            throw new InvalidDataException("The imported Lua contains no usable content depots.");
        if (keyed.Any(entry => entry.Key is null ||
            !Regex.IsMatch(entry.Key, "^[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant)))
            throw new InvalidDataException("The imported Lua contains an invalid depot decryption key.");

        bool pluginsWereEnabled = Regex.IsMatch(original,
            @"(?im)^Plugins:[ \t]*yes(?:[ \t]*(?:#.*)?)?$");
        var lines = original.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1] == "") lines.RemoveAt(lines.Count - 1);
        SetScalar(lines, "API", "yes");
        SetScalar(lines, "Plugins", "yes");
        AddListItem(lines, "AdditionalApps", appId);
        foreach (var item in entries.Where(entry => !entry.HasKey && entry.Id != appId))
            AddListItem(lines, "AdditionalApps", item.Id);

        int manifests = 0;
        foreach (var entry in keyed)
        {
            AddListItem(lines, "AdditionalDepots", entry.Id);
            SetMapping(lines, "DecryptionKeys", entry.Id.ToString(), entry.Key!);
            string? gid = entry.ManifestId;
            if (gid is not null)
            {
                if (!ulong.TryParse(gid, out ulong parsed) || parsed == 0)
                    throw new InvalidDataException($"Depot {entry.Id} has an invalid manifest ID.");
                SetMapping(lines, "ManifestIds", entry.Id.ToString(), gid,
                    allowedManifestChange: ownDepots?.Contains(entry.Id) == true, manifestDepot: entry.Id);
                manifests++;
            }
        }

        foreach (var (tokenAppId, token) in lua.AppTokens)
        {
            if (tokenAppId is <= 0 or > uint.MaxValue || token == 0)
                throw new InvalidDataException("The imported Lua contains an invalid app token.");
            SetMapping(lines, "AppTokens", tokenAppId.ToString(), token.ToString());
        }

        string updated = string.Join("\n", lines) + "\n";
        SlsYamlValidation.Validate(updated);
        return new Prepared(updated, keyed.Length,
            entries.Count(entry => !entry.HasKey && entry.Id != appId), manifests)
        {
            RequiresPluginRestart = !pluginsWereEnabled
        };
    }

    internal static string RemoveRegistration(string original, long appId)
    {
        if (appId is <= 0 or > uint.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(appId));
        original = SlsYamlValidation.NormalizeKnownListIndentation(original);
        SlsYamlValidation.Validate(original);
        var lines = original.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1] == "") lines.RemoveAt(lines.Count - 1);
        var bounds = FindSection(lines, "AdditionalApps");
        if (bounds.Start < 0) return original;
        for (int i = bounds.End - 1; i > bounds.Start; i--)
        {
            string line = lines[i].Trim();
            if (line == "- " + appId || line == "- '" + appId + "'" ||
                line == "- \"" + appId + "\"")
                lines.RemoveAt(i);
        }
        string updated = string.Join("\n", lines) + "\n";
        SlsYamlValidation.Validate(updated);
        return updated;
    }

    internal static Prepared RegisterFile(string configPath, long appId, LuaContents lua,
        IReadOnlySet<long>? ownDepots = null)
    {
        if (!File.Exists(configPath))
            throw new FileNotFoundException("SLSsteam config.yaml is missing. Configure SLSsteam first.", configPath);
        using var gate = new Mutex(false, "LuaToolsGui.SlsConfig");
        bool acquired = false;
        try
        {
            try { acquired = gate.WaitOne(TimeSpan.FromSeconds(10)); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new IOException("SLSsteam config is busy.");
            string current = File.ReadAllText(configPath);
            Prepared prepared = Prepare(current, appId, lua, ownDepots);
            if (prepared.Text != current)
            {
                WriteAtomic(configPath, prepared.Text);
                return prepared with { ConfigChanged = true };
            }
            return prepared;
        }
        finally { if (acquired) gate.ReleaseMutex(); }
    }

    internal static void UnregisterFile(string configPath, long appId)
    {
        if (!File.Exists(configPath)) throw new FileNotFoundException("SLSsteam config.yaml was not found.", configPath);
        using var gate = new Mutex(false, "LuaToolsGui.SlsConfig");
        bool acquired = false;
        try
        {
            try { acquired = gate.WaitOne(TimeSpan.FromSeconds(10)); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new IOException("SLSsteam config is busy.");
            string current = File.ReadAllText(configPath);
            string next = SlsManifestPinSync.PreparePins(RemoveRegistration(current, appId), appId,
                new Dictionary<long, ulong>());
            if (next != current) WriteAtomic(configPath, next);
        }
        finally { if (acquired) gate.ReleaseMutex(); }
    }

    private static void WriteAtomic(string path, string value)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, value);
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            SlsYamlValidation.Validate(value);
            SlsYamlValidation.BackupIfMissing(path);
            File.Move(temporary, path, overwrite: true);
        }
        finally { try { File.Delete(temporary); } catch (IOException) { } }
    }

    private static (int Start, int End) FindSection(List<string> lines, string name)
    {
        int start = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            var match = Regex.Match(lines[i], "^" + Regex.Escape(name) + ":(.*)$");
            if (!match.Success) continue;
            if (start >= 0) throw new InvalidDataException($"SLSsteam config repeats section {name}.");
            string inline = match.Groups[1].Value.Trim();
            if (inline.Length > 0 && !inline.StartsWith('#'))
                throw new InvalidDataException($"SLSsteam section {name} uses unsupported inline YAML.");
            start = i;
        }
        if (start < 0) return (-1, -1);
        int end = start + 1;
        while (end < lines.Count &&
            !Regex.IsMatch(lines[end], "^[A-Za-z_][A-Za-z0-9_-]*:"))
            end++;
        return (start, end);
    }

    private static void SetScalar(List<string> lines, string key, string value)
    {
        var matches = Enumerable.Range(0, lines.Count).Where(i =>
            Regex.IsMatch(lines[i], "^" + Regex.Escape(key) + ":")).ToArray();
        if (matches.Length > 1) throw new InvalidDataException($"SLSsteam config repeats setting {key}.");
        if (matches.Length == 0) lines.Add(key + ": " + value);
        else lines[matches[0]] = key + ": " + value;
    }

    private static void AddListItem(List<string> lines, string section, long value)
    {
        var bounds = FindSection(lines, section);
        if (bounds.Start < 0)
        {
            lines.Add(section + ":");
            bounds = (lines.Count - 1, lines.Count);
        }
        for (int i = bounds.Start + 1; i < bounds.End; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed == "- " + value || trimmed == "- '" + value + "'" ||
                trimmed == "- \"" + value + "\"")
                return;
            if (Regex.IsMatch(lines[i], "^\\s{2}[0-9]+:"))
                throw new InvalidDataException($"{section} must use YAML list entries; the existing mapping requires migration.");
        }
        lines.Insert(bounds.End, "  - " + value);
    }

    private static void SetMapping(List<string> lines, string section, string key, string value,
        bool allowedManifestChange = false, long? manifestDepot = null)
    {
        var bounds = FindSection(lines, section);
        if (bounds.Start < 0)
        {
            lines.Add(section + ":");
            bounds = (lines.Count - 1, lines.Count);
        }
        string newLine = "  " + key + ": \"" + value + "\"";
        var keyLine = new Regex("^\\s{2}['\"]?" + Regex.Escape(key) +
            "['\"]?:\\s*['\"]?([^'\"#\\s]+)", RegexOptions.CultureInvariant);
        for (int i = bounds.Start + 1; i < bounds.End; i++)
        {
            var match = keyLine.Match(lines[i]);
            if (!match.Success) continue;
            if (string.Equals(match.Groups[1].Value, value, StringComparison.OrdinalIgnoreCase)) return;
            if (allowedManifestChange)
            {
                var existingValue = match.Groups[1];
                lines[i] = lines[i].Remove(existingValue.Index, existingValue.Length)
                    .Insert(existingValue.Index, value);
                return;
            }
            if (manifestDepot is { } depot) throw new ManifestConflictException(depot);
            throw new InvalidDataException($"Existing {section} value for {key} conflicts with the imported Lua.");
        }
        lines.Insert(bounds.End, newLine);
    }
}
