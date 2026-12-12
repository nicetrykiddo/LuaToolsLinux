namespace LuaToolsGui.Services;

/// <summary>Absolute per-user configuration root, including when XDG_CONFIG_HOME does not exist yet.</summary>
public static class AppPaths
{
    public static string ConfigRoot
    {
        get
        {
            if (OperatingSystem.IsLinux())
            {
                string? xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
                if (!string.IsNullOrWhiteSpace(xdg) && Path.IsPathRooted(xdg)) return xdg;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            }
            return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        }
    }

    public static string DataDir => Path.Combine(ConfigRoot, "LuaToolsGui");

    public static string DataRoot =>
        Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg &&
        Path.IsPathFullyQualified(xdg) ? xdg :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
}
