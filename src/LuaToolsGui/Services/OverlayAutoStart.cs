using System.Diagnostics;

namespace LuaToolsGui.Services;

/// <summary>Controls the packaged XDG desktop startup entry for the standalone overlay.</summary>
internal static class OverlayAutoStart
{
    private const string EntryName = "luatools-overlay.desktop";
    private const string PackageEntry = "/etc/xdg/autostart/luatools-overlay.desktop";

    private static string UserEntry(string configRoot) => Path.Combine(configRoot, "autostart", EntryName);

    internal static bool IsDisabled(string? configRoot = null)
    {
        string path = UserEntry(configRoot ?? AppPaths.ConfigRoot);
        try { return File.Exists(path) && File.ReadLines(path).Any(line =>
            line.Trim().Equals("Hidden=true", StringComparison.OrdinalIgnoreCase)); }
        catch { return false; }
    }

    internal static bool IsEnabled(string? configRoot = null, string? packageEntry = null) =>
        File.Exists(packageEntry ?? PackageEntry) && !IsDisabled(configRoot);

    internal static bool IsPackaged => File.Exists(PackageEntry);

    internal static void SetEnabled(bool enabled, string? configRoot = null, string? packageEntry = null)
    {
        string path = UserEntry(configRoot ?? AppPaths.ConfigRoot);
        if (enabled)
        {
            if (!File.Exists(packageEntry ?? PackageEntry))
                throw new FileNotFoundException("Install the Arch package to enable automatic overlay startup.");
            if (File.Exists(path)) File.Delete(path);
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "[Desktop Entry]\nType=Application\nName=LuaTools overlay\nHidden=true\n");
        }
    }

    internal static void StartIfEnabled()
    {
        if (!OperatingSystem.IsLinux() || !IsEnabled()) return;
        string? exe = File.Exists("/usr/bin/luatools-linux")
            ? "/usr/bin/luatools-linux" : Environment.ProcessPath;
        Start(exe);
    }

    /// <summary>Start only the headless overlay, never the Avalonia desktop window.</summary>
    internal static bool Start(string? exe)
    {
        if (exe is null) return false;
        try
        {
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
            if (Path.GetFileName(exe) == "dotnet")
                start.ArgumentList.Add(typeof(Program).Assembly.Location);
            start.ArgumentList.Add("--overlay-service");
            using var process = Process.Start(start);
            return process is not null;
        }
        catch { return false; }
    }
}
