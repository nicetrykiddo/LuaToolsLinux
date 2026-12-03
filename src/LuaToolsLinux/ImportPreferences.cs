using System.Text.Json;

namespace LuaToolsLinux;

internal static class ImportPreferences
{
    private static string PathOnDisk => Path.Combine(AppPaths.ConfigRoot, "import.json");

    private static Dictionary<string, bool> Load()
    {
        try
        {
            if (!File.Exists(PathOnDisk)) return new();
            return JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(PathOnDisk)) ?? new();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            AppPaths.Log(ex);
            return new();
        }
    }

    public static bool ReadAutoUpdate() => Load().GetValueOrDefault("autoUpdate", true);
    public static bool ReadFastFetch() => Load().GetValueOrDefault("fastFetch", false);

    public static void SaveAutoUpdate(bool enabled) => Save("autoUpdate", enabled);
    public static void SaveFastFetch(bool enabled) => Save("fastFetch", enabled);

    private static void Save(string key, bool enabled)
    {
        var prefs = Load();
        prefs[key] = enabled;
        var path = PathOnDisk;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(prefs));
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
