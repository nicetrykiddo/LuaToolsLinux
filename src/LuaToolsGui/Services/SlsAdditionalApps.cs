using System.Globalization;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace LuaToolsGui.Services;

/// <summary>
/// SLSsteam exposes injected games through AdditionalApps, not through the
/// installation API alone. Update only that YAML list and retain comments,
/// user preferences, permissions, and a backup.
/// </summary>
internal static class SlsAdditionalApps
{
    internal static bool Ensure(long appId, string? path = null)
    {
        if (appId is <= 0 or > uint.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(appId));
        path ??= SlsConfig.ConfigPath;
        using var gate = new Mutex(false, "LuaToolsGui.SlsConfig");
        bool acquired;
        try { acquired = gate.WaitOne(TimeSpan.FromSeconds(10)); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired)
            throw new IOException("SLSsteam configuration is busy.");

        try
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("SLSsteam config.yaml does not exist yet.", path);
            string original = File.ReadAllText(path);
            SlsYamlValidation.Validate(original);

            var yaml = new YamlStream();
            yaml.Load(new StringReader(original));
            if (yaml.Documents.Count != 1 ||
                yaml.Documents[0].RootNode is not YamlMappingNode root)
                throw new InvalidDataException("Expected one SLSsteam YAML mapping.");

            string id = appId.ToString(CultureInfo.InvariantCulture);
            if (root.Children.TryGetValue(new YamlScalarNode("AdditionalApps"), out var value) &&
                value is YamlSequenceNode sequence &&
                sequence.Children.OfType<YamlScalarNode>().Any(entry => entry.Value == id))
                return false;

            string nl = original.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var section = Regex.Match(original,
                @"(?m)^AdditionalApps:[ \t]*(?:#[^\r\n]*)?(?:\r?\n|$)");
            string updated;
            if (section.Success)
            {
                int insertAt = section.Index + section.Length;
                string addition = (section.Value.EndsWith('\n') ? "" : nl) + "  - " + id + nl;
                updated = original.Insert(insertAt, addition);
            }
            else
            {
                updated = original +
                    (original.Length == 0 || original.EndsWith('\n') ? "" : nl) +
                    "AdditionalApps:" + nl + "  - " + id + nl;
            }
            SlsYamlValidation.Validate(updated);

            string stage = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(stage, updated);
                if (OperatingSystem.IsLinux())
                    File.SetUnixFileMode(stage, File.GetUnixFileMode(path));
                SlsYamlValidation.BackupIfMissing(path);
                File.Move(stage, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(stage)) File.Delete(stage);
            }
            return true;
        }
        finally { gate.ReleaseMutex(); }
    }
}
