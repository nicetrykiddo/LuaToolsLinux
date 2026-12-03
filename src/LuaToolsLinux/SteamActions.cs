using System.Diagnostics;

namespace LuaToolsLinux;

internal static class SteamActions
{
    public static string? ParseAppId(string? input)
    {
        input = input?.Trim();
        if (SteamLibrary.IsAppId(input)) return input;
        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !string.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort ||
            !(uri.Host == "store.steampowered.com" || uri.Host == "steamdb.info"))
            return null;
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && parts[0] == "app" && SteamLibrary.IsAppId(parts[1]) ? parts[1] : null;
    }

    public static void OpenClient(string action, string? appId = null)
    {
        var uri = action switch
        {
            "library" => "steam://nav/games",
            "downloads" => "steam://nav/downloads",
            "settings" => "steam://settings",
            "install" or "run" or "validate" or "uninstall" when SteamLibrary.IsAppId(appId) => $"steam://{action}/{appId}",
            _ => throw new ArgumentException("Unsupported Steam action or invalid app ID.")
        };
        try { Open(uri); }
        catch (System.ComponentModel.Win32Exception)
        {
            Start("steam", uri);
        }
    }

    public static void OpenStore(string id)
    {
        if (!SteamLibrary.IsAppId(id)) throw new ArgumentException("Invalid app ID.");
        Open($"https://store.steampowered.com/app/{id}/");
    }

    public static void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException(path);
        Open(Path.GetFullPath(path));
    }

    public static void OpenReleases() => Open("https://github.com/nicetrykiddo/LuaToolsLinux/releases");
    public static void OpenWeb(string url) => Open(url);

    private static void Open(string target)
    {
        Start("xdg-open", target);
    }

    private static void Start(string executable, string argument)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false };
        start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not launch {executable}.");
    }

    public static string FormatSize(ulong bytes)
    {
        string[] units = { "B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB" };
        double size = bytes;
        int unit = 0;
        while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
        return $"{size:0.##} {units[unit]}";
    }
}
