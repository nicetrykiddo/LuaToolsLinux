namespace LuaToolsLinux;

internal static class AppPaths
{
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string Xdg(string variable, string fallback)
    {
        var path = Environment.GetEnvironmentVariable(variable);
        return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) ? path : fallback;
    }

    public static string ConfigRoot => Path.Combine(Xdg("XDG_CONFIG_HOME", Path.Combine(Home, ".config")), "luatools-linux");
    public static string DataRoot => Xdg("XDG_DATA_HOME", Path.Combine(Home, ".local", "share"));
    public static string StateRoot => Path.Combine(Xdg("XDG_STATE_HOME", Path.Combine(Home, ".local", "state")), "luatools-linux");
    public static string LogFile => Path.Combine(StateRoot, "errors.log");

    private static readonly object LogLock = new();

    public static void Log(Exception ex)
    {
        Console.Error.WriteLine(ex);
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(StateRoot);
                if (File.Exists(LogFile) && new FileInfo(LogFile).Length > 1024 * 1024)
                    File.Move(LogFile, LogFile + ".previous", overwrite: true);
                File.AppendAllText(LogFile, $"{DateTimeOffset.UtcNow:O} {ex}{Environment.NewLine}");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Could not write diagnostic log: " + error.Message);
        }
    }
}
