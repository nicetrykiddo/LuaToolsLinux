using System.Text.Json;

namespace LuaToolsLinux;

internal static class LocalSettings
{
    private static string ConfigFile => Path.Combine(
        AppPaths.ConfigRoot, "settings.json");

    public static string? ReadSteamPath(out string? warning)
    {
        warning = null;
        var file = ConfigFile;
        if (!File.Exists(file)) return null;
        try
        {
            var path = JsonSerializer.Deserialize<string>(File.ReadAllText(file));
            if (path is not null && (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)))
                throw new JsonException("Steam path must be absolute.");
            return path;
        }
        catch (JsonException ex)
        {
            var backup = file + ".invalid-" + Guid.NewGuid().ToString("N");
            try
            {
                File.Move(file, backup);
                warning = "Invalid settings recovered. A backup was saved at " + backup;
            }
            catch (Exception moveError) when (moveError is IOException or UnauthorizedAccessException)
            {
                warning = "Invalid settings could not be backed up; using automatic detection for this session.";
                AppPaths.Log(moveError);
            }
            AppPaths.Log(ex);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warning = "Settings are temporarily inaccessible; using automatic detection for this session.";
            AppPaths.Log(ex);
            return null;
        }
    }

    public static void SaveSteamPath(string? path)
    {
        if (path is not null && !Path.IsPathFullyQualified(path))
            throw new ArgumentException("Steam path must be absolute.");
        var file = ConfigFile;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, path);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, file, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppPaths.Log(ex); }
        }
    }
}
