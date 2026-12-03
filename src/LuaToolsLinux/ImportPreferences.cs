using System.Text.Json;

namespace LuaToolsLinux;

internal static class ImportPreferences
{
    private static string PathOnDisk => Path.Combine(AppPaths.ConfigRoot, "import.json");
    public static bool ReadAutoUpdate()
    {
        try
        {
            if (!File.Exists(PathOnDisk)) return true;
            var value = JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(PathOnDisk));
            return value?.GetValueOrDefault("autoUpdate", true) ?? true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            AppPaths.Log(ex);
            return true;
        }
    }

    public static void SaveAutoUpdate(bool enabled)
    {
        var path = PathOnDisk;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(new Dictionary<string, bool> { ["autoUpdate"] = enabled }));
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
