using System.Globalization;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace LuaToolsGui.Services;

/// <summary>
/// Connects LuaTools' Steam Lua imports to upstream SLSsteam's AdditionalApps.
/// This is intentionally NOT a replacement for SLSsteam and does not synthesize
/// Steam installation records. Only entries carrying our marker may be removed.
/// </summary>
internal static class SlsAppRegistration
{
    private const string Marker = "LuaToolsLinux-managed";
    private const string LockName = "LuaToolsGui.SlsConfig";
    private static readonly Regex Heading = new(
        @"^AdditionalApps:\s*(?:#.*)?$", RegexOptions.CultureInvariant);
    private static readonly Regex EmptyHeading = new(
        @"^AdditionalApps:\s*\[\s*\]\s*(?:#.*)?$", RegexOptions.CultureInvariant);
    private static readonly Regex TopLevel = new(
        @"^[A-Za-z_][A-Za-z0-9_-]*:", RegexOptions.CultureInvariant);

    internal static bool Register(long appId, string? path = null)
    {
        ValidateId(appId);
        path ??= SlsConfig.ConfigPath;
        if (!File.Exists(path))
            throw new FileNotFoundException("SLSsteam config.yaml is missing; Lua imported, but Steam Library registration was not possible.", path);
        return Change(path, text => RegisterText(appId, text));
    }

    // A pure transform allows app and depot changes to be committed in one
    // validated, atomic configuration replacement.
    internal static string? RegisterText(long appId, string text)
    {
            ValidateId(appId);
            var stream = Parse(text);
            var root = (YamlMappingNode)stream.Documents[0].RootNode;
            var key = new YamlScalarNode("AdditionalApps");
            if (root.Children.TryGetValue(key, out var value))
            {
                if (value is YamlSequenceNode existing && existing.Children.Any(node =>
                    node is YamlScalarNode scalar && scalar.Value == IdText(appId)))
                    return null; // user-owned entry; never take responsibility for it.
                if (value is not YamlSequenceNode &&
                    value is not YamlScalarNode { Value: null or "" })
                    throw new InvalidDataException("AdditionalApps is not a list; edit SLSsteam configuration manually.");
            }

            string lineEnding = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
            int header = lines.FindIndex(line => Heading.IsMatch(line) || EmptyHeading.IsMatch(line));
            string entry = "  - " + IdText(appId) + " # " + Marker;
            if (header < 0)
            {
                if (lines.Count > 0 && lines[^1] == "") lines.RemoveAt(lines.Count - 1);
                if (lines.Count > 0 && lines[^1] != "") lines.Add("");
                lines.Add("AdditionalApps:");
                lines.Add(entry);
            }
            else
            {
                bool inlineEmpty = EmptyHeading.IsMatch(lines[header]);
                if (!inlineEmpty && !Heading.IsMatch(lines[header]))
                    throw new InvalidDataException("Unsupported inline AdditionalApps formatting.");
                if (inlineEmpty) lines[header] = "AdditionalApps:";
                int boundary = header + 1;
                while (boundary < lines.Count && !TopLevel.IsMatch(lines[boundary]))
                    boundary++;
                // Split leaves an empty sentinel after the file's trailing newline.
                // Inserting after it adds an unwanted blank line before the first app.
                if (boundary == lines.Count)
                    while (boundary > header + 1 && lines[boundary - 1].Length == 0)
                        boundary--;
                lines.Insert(boundary, entry);
            }
            return string.Join(lineEnding, lines).TrimEnd('\r', '\n') + lineEnding;
    }

    internal static bool UnregisterManaged(long appId, string? path = null)
    {
        ValidateId(appId);
        path ??= SlsConfig.ConfigPath;
        if (!File.Exists(path)) return false;
        return Change(path, text => UnregisterManagedText(appId, text));
    }

    internal static string? UnregisterManagedText(long appId, string text)
    {
            ValidateId(appId);
            Parse(text);
            var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
            int header = lines.FindIndex(line => Heading.IsMatch(line) || EmptyHeading.IsMatch(line));
            if (header < 0) return null;
            int boundary = header + 1;
            while (boundary < lines.Count && !TopLevel.IsMatch(lines[boundary]))
                boundary++;
            string expected = "  - " + IdText(appId) + " # " + Marker;
            int managed = -1;
            for (int i = header + 1; i < boundary; i++)
                if (lines[i].Trim() == expected.Trim()) { managed = i; break; }
            if (managed < 0) return null;
            lines.RemoveAt(managed);
            string lineEnding = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            return string.Join(lineEnding, lines).TrimEnd('\r', '\n') + lineEnding;
    }

    internal static bool IsRegistered(long appId, string? path = null)
    {
        ValidateId(appId);
        path ??= SlsConfig.ConfigPath;
        if (!File.Exists(path)) return false;
        var yaml = Parse(File.ReadAllText(path));
        var root = (YamlMappingNode)yaml.Documents[0].RootNode;
        return root.Children.TryGetValue(new YamlScalarNode("AdditionalApps"), out var node) &&
            node is YamlSequenceNode items && items.Children.Any(entry =>
                entry is YamlScalarNode item && item.Value == IdText(appId));
    }

    private static YamlStream Parse(string text)
    {
        SlsYamlValidation.Validate(text);
        var yaml = new YamlStream();
        yaml.Load(new StringReader(text));
        return yaml;
    }

    internal static bool Change(string path, Func<string, string?> transform)
    {
        using var gate = new Mutex(false, LockName);
        bool acquired = false;
        try
        {
            try { acquired = gate.WaitOne(TimeSpan.FromSeconds(10)); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new IOException("SLSsteam config is busy.");
            if (new FileInfo(path).LinkTarget is not null)
                throw new IOException("SLSsteam config is a symlink; LuaTools won't overwrite it.");
            string original = File.ReadAllText(path);
            string? updated = transform(original);
            if (updated is null || updated == original) return false;
            Parse(updated); // validate before modifying persistent configuration.
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                // An imported depot key is sensitive. Apply restrictive
                // permissions at CREATE time, not after writing plaintext.
                var options = new FileStreamOptions
                {
                    Mode = FileMode.CreateNew, Access = FileAccess.Write,
                    Share = FileShare.None
                };
                if (OperatingSystem.IsLinux())
                    options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using (var output = new FileStream(tmp, options))
                using (var writer = new StreamWriter(output))
                {
                    writer.Write(updated);
                    writer.Flush();
                    output.Flush(flushToDisk: true);
                }
                SlsYamlValidation.BackupIfMissing(path);
                File.Move(tmp, path, overwrite: true);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
            return true;
        }
        finally { if (acquired) gate.ReleaseMutex(); }
    }

    private static void ValidateId(long appId)
    {
        if (appId is <= 0 or > uint.MaxValue) throw new ArgumentOutOfRangeException(nameof(appId));
    }

    private static string IdText(long appId) => appId.ToString(CultureInfo.InvariantCulture);
}
