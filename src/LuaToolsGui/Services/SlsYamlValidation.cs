using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace LuaToolsGui.Services;

/// <summary>Reject malformed SLSsteam configuration before overwriting it.</summary>
internal static class SlsYamlValidation
{
    private static readonly HashSet<string> BooleanSettings = new(StringComparer.Ordinal)
    {
        "API", "Plugins", "DisableFamilyShareLock", "UseWhitelist", "SafeMode",
        "WarnHashMissmatch", "NotifyInit", "DisableCloud", "DisableUpdates",
        "DumpClientInterfaces", "ExtendedLogging", "AutoUpdateApps"
    };
    private static readonly HashSet<string> ListSettings = new(StringComparer.Ordinal)
    {
        "AdditionalApps", "AdditionalDepots", "AppIds", "DepotBlacklist"
    };
    private static readonly HashSet<string> MapSettings = new(StringComparer.Ordinal)
    {
        "DecryptionKeys", "ManifestIds", "AppTokens", "MRCIds", "ManifestPins",
        "CDKeys", "GameTitles", "FakeAppIds", "SubscriptionTimestamps",
        "SteamIdOverride", "LaunchOptions"
    };

    internal static string NormalizeKnownListIndentation(string text)
    {
        string[] lines = text.Replace("\r\n", "\n").Split('\n');
        string section = "";
        bool changed = false;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            var heading = Regex.Match(line, @"^([A-Za-z_][A-Za-z0-9_-]*):(?:\s*(?:#.*)?)?$");
            if (heading.Success)
            {
                section = ListSettings.Contains(heading.Groups[1].Value)
                    ? heading.Groups[1].Value : "";
                continue;
            }
            if (line.Length == 0 || line.TrimStart().StartsWith('#'))
                continue;
            if (section.Length > 0 &&
                Regex.IsMatch(line, @"^-\s+\d+\s*(?:#.*)?$"))
            {
                lines[i] = "  " + line;
                changed = true;
                continue;
            }
            if (!char.IsWhiteSpace(line[0]))
                section = "";
        }
        return changed ? string.Join("\n", lines) : text;
    }

    internal static void BackupIfMissing(string path)
    {
        if (!File.Exists(path)) return;
        string backup = path + ".luatools.bak";
        if (File.Exists(backup))
        {
            if (new FileInfo(backup).LinkTarget is not null)
                throw new IOException("SLSsteam backup is a symlink; refusing to modify it.");
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(backup, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            return;
        }
        string temp = backup + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None
            };
            if (OperatingSystem.IsLinux())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var input = File.OpenRead(path))
            using (var output = new FileStream(temp, options))
            {
                input.CopyTo(output);
                output.Flush(flushToDisk: true);
            }
            File.Move(temp, backup, overwrite: false);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    internal static bool RepairFile(string path)
    {
        using var gate = new Mutex(false, "LuaToolsGui.SlsConfig");
        bool acquired = false;
        try
        {
            try { acquired = gate.WaitOne(TimeSpan.FromSeconds(10)); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new IOException("SLSsteam config is busy.");
            if (new FileInfo(path).LinkTarget is not null)
                throw new IOException("SLSsteam config is a symlink; refusing to replace it.");
            string original = File.ReadAllText(path);
            string repaired = NormalizeKnownListIndentation(original);
            Validate(repaired);
            if (original == repaired) return false;
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var options = new FileStreamOptions
                {
                    Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None
                };
                if (OperatingSystem.IsLinux())
                    options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using (var output = new FileStream(temp, options))
                using (var writer = new StreamWriter(output))
                {
                    writer.Write(repaired);
                    writer.Flush();
                    output.Flush(flushToDisk: true);
                }
                BackupIfMissing(path);
                File.Move(temp, path, overwrite: true);
                return true;
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
        finally
        {
            if (acquired) gate.ReleaseMutex();
        }
    }

    internal static void Validate(string text)
    {
        // Empty source is supported when creating a fresh complete mapping.
        if (string.IsNullOrWhiteSpace(text)) return;
        var topLevel = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in text.Replace("\r\n", "\n").Split('\n'))
        {
            var match = Regex.Match(line, @"^([A-Za-z_][A-Za-z0-9_-]*):");
            if (!match.Success) continue;
            string name = match.Groups[1].Value;
            if (!topLevel.Add(name))
                throw new InvalidDataException("SLSsteam config repeats " +
                    (ListSettings.Contains(name) || MapSettings.Contains(name)
                        ? "section " : "setting ") + name + ".");
        }

        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(text));
            if (stream.Documents.Count != 1 ||
                stream.Documents[0].RootNode is not YamlMappingNode root)
                throw new InvalidDataException("SLSsteam config.yaml must contain one YAML mapping.");

            foreach (var pair in root.Children)
            {
                if (pair.Key is not YamlScalarNode key || key.Value is not string name)
                    throw new InvalidDataException("SLSsteam config contains an invalid setting name.");
                if (BooleanSettings.Contains(name) &&
                    (pair.Value is not YamlScalarNode value ||
                    !Regex.IsMatch(value.Value ?? "", @"^(?:yes|no|true|false|on|off|0|1)$",
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
                    throw new InvalidDataException("SLSsteam config setting " + name +
                        " must be a boolean.");
                // Empty YAML sections are valid: our writer fills them with entries.
                bool emptySection = pair.Value is YamlScalarNode empty &&
                    string.IsNullOrEmpty(empty.Value);
                if (ListSettings.Contains(name) && pair.Value is not YamlSequenceNode &&
                    !emptySection)
                    throw new InvalidDataException("SLSsteam config section " + name +
                        " must be a list.");
                if (MapSettings.Contains(name) && pair.Value is not YamlMappingNode &&
                    !emptySection)
                    throw new InvalidDataException("SLSsteam config section " + name +
                        " must be a mapping.");
            }
        }
        catch (YamlException ex)
        {
            // Never echo content: the YAML may contain keys and authentication tokens.
            throw new InvalidDataException(
                $"SLSsteam config.yaml contains invalid YAML near line {ex.Start.Line + 1}.", ex);
        }
    }
}
