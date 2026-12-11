using System.Text.RegularExpressions;

namespace LuaToolsGui.Services;

internal static class SlsManifestPinSync
{
    internal static string ConfigPath
    {
        get
        {
            string? xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            string root = !string.IsNullOrWhiteSpace(xdg) && Path.IsPathRooted(xdg)
                ? xdg : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            return Path.Combine(root, "SLSsteam", "config.yaml");
        }
    }

    private static readonly Regex Pin = new(
        @"^\s*setManifestid\s*\(\s*(\d+)\s*,\s*[""']?(\d+)[""']?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    internal static IReadOnlyDictionary<long, ulong> ReadPins(string lua)
    {
        var pins = new Dictionary<long, ulong>();
        foreach (string line in lua.Split('\n'))
        {
            if (line.TrimStart().StartsWith("--", StringComparison.Ordinal)) continue;
            var match = Pin.Match(line);
            if (match.Success && long.TryParse(match.Groups[1].Value, out long depot) &&
                ulong.TryParse(match.Groups[2].Value, out ulong gid) && depot > 0 && gid > 0)
                pins[depot] = gid;
        }
        return pins;
    }

    internal static void Sync(long appId, string? luaPath)
    {
        if (!File.Exists(ConfigPath)) throw new IOException("slsteam-moon config.yaml is missing.");
        var pins = luaPath is not null && File.Exists(luaPath)
            ? ReadPins(File.ReadAllText(luaPath)) : new Dictionary<long, ulong>();
        UpdateConfig(ConfigPath, appId, pins);
    }

    internal static void UpdateConfig(string config, long appId, IReadOnlyDictionary<long, ulong> pins) =>
        WithConfigLock(() => UpdateConfigCore(config, appId, pins));

    private static void UpdateConfigCore(string config, long appId, IReadOnlyDictionary<long, ulong> pins) =>
        WriteConfig(config, PreparePins(File.ReadAllText(config), appId, pins));

    internal static string PreparePins(string original, long appId, IReadOnlyDictionary<long, ulong> pins)
    {
        if (appId <= 0 || appId > uint.MaxValue) throw new ArgumentOutOfRangeException(nameof(appId));
        original = SlsYamlValidation.NormalizeKnownListIndentation(original);
        SlsYamlValidation.Validate(original);
        var lines = original.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1] == "") lines.RemoveAt(lines.Count - 1);
        var matching = Enumerable.Range(0, lines.Count)
            .Where(index => lines[index].StartsWith("ManifestPins:", StringComparison.Ordinal)).ToArray();
        if (matching.Length > 1 ||
            (matching.Length == 1 && lines[matching[0]].Trim() != "ManifestPins:"))
            throw new IOException("ManifestPins must be a single top-level YAML mapping.");
        int header = matching.Length == 1 ? matching[0] : -1;
        if (header < 0)
        {
            if (pins.Count == 0) return original;
            lines.Add("ManifestPins:");
            header = lines.Count - 1;
        }
        int end = header + 1;
        while (end < lines.Count &&
            (lines[end].Length == 0 || char.IsWhiteSpace(lines[end][0]) ||
             lines[end].TrimStart().StartsWith('#'))) end++;
        string entry = "  " + appId + ":";
        int start = lines.FindIndex(header + 1, end - header - 1, line => line == entry);
        if (start >= 0)
        {
            int next = start + 1;
            while (next < end && (lines[next].Length == 0 || lines[next].StartsWith("    "))) next++;
            lines.RemoveRange(start, next - start);
            end -= next - start;
        }
        if (pins.Count > 0)
        {
            var added = new List<string> { entry, "    locked: true", "    depots:" };
            added.AddRange(pins.OrderBy(pin => pin.Key).Select(pin => $"      {pin.Key}: \"{pin.Value}\""));
            lines.InsertRange(end, added);
        }
        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }

    internal static void SetAutoUpdate(bool enabled) => WithConfigLock(() => SetAutoUpdateCore(enabled));

    private static void SetAutoUpdateCore(bool enabled)
    {
        string config = ConfigPath;
        if (!File.Exists(config)) throw new IOException("slsteam-moon config.yaml is missing.");
        string original = SlsYamlValidation.NormalizeKnownListIndentation(File.ReadAllText(config));
        SlsYamlValidation.Validate(original);
        var lines = original.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1] == "") lines.RemoveAt(lines.Count - 1);
        int index = lines.FindIndex(line => line.StartsWith("AutoUpdateApps:", StringComparison.Ordinal));
        string value = "AutoUpdateApps: " + (enabled ? "yes" : "no");
        if (index >= 0) lines[index] = value;
        else lines.Add(value);
        WriteConfig(config, string.Join(Environment.NewLine, lines) + Environment.NewLine);
    }

    private static void WithConfigLock(Action write)
    {
        using var gate = new Mutex(false, "LuaToolsGui.SlsConfig");
        bool acquired = false;
        try
        {
            try { acquired = gate.WaitOne(TimeSpan.FromSeconds(10)); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new IOException("slsteam-moon configuration is busy. Retry the action.");
            write();
        }
        finally { if (acquired) gate.ReleaseMutex(); }
    }

    private static void WriteConfig(string config, string target)
    {
        SlsYamlValidation.Validate(target);
        if (File.ReadAllText(config) == target) return;
        string temp = config + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, target);
            if (OperatingSystem.IsLinux()) File.SetUnixFileMode(temp, File.GetUnixFileMode(config));
            SlsYamlValidation.BackupIfMissing(config);
            File.Move(temp, config, overwrite: true);
        }
        finally { try { File.Delete(temp); } catch { } }
    }
}
