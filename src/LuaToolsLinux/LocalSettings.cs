using System.Text.Json;

namespace LuaToolsLinux;

internal static class LocalSettings
{
    private static string ConfigFile
    {
        get
        {
            var root = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (string.IsNullOrWhiteSpace(root))
                root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            return Path.Combine(root, "luatools-linux", "settings.json");
        }
    }

    public static string? ReadSteamPath()
    {
        if (!File.Exists(ConfigFile)) return null;
        return JsonSerializer.Deserialize<string>(File.ReadAllText(ConfigFile));
    }

    public static void SaveSteamPath(string? path)
    {
        var file = ConfigFile;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(path));
            File.Move(temp, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
