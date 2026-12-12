using System.Diagnostics;

namespace LuaToolsGui.Services;

internal sealed record NativeSlsInstallation(string ModulePath, string LauncherPath, bool IsPackaged)
{
    internal static NativeSlsInstallation? Find(string? homeDirectory = null, string systemDirectory = "/usr")
    {
        if (!OperatingSystem.IsLinux()) return null;

        string module = Path.Combine(systemDirectory, "lib", "libSLSsteam.so");
        string launcher = Path.Combine(systemDirectory, "share", "applications", "SLSsteam.desktop");
        if (File.Exists(module) && File.Exists(launcher))
            return new(module, launcher, IsPackaged: true);

        homeDirectory ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(homeDirectory)) return null;
        string userRoot = Path.Combine(homeDirectory, ".local", "share", "SLSsteam");
        // Earlier LuaTools versions installed Moon in upstream's per-user directory.
        if (File.Exists(Path.Combine(userRoot, "pattern-refresh"))) return null;
        module = Path.Combine(userRoot, "SLSsteam.so");
        launcher = Path.Combine(userRoot, "path", "steam");
        return File.Exists(module) && File.Exists(launcher)
            ? new(module, launcher, IsPackaged: false) : null;
    }

    internal ProcessStartInfo BuildLaunchInfo()
    {
        var launch = new ProcessStartInfo(IsPackaged ? "/usr/bin/gio" : LauncherPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (IsPackaged)
        {
            // Delegate to the upstream desktop entry. Steam reads the browser-debug marker
            // after the user has set up the LuaTools overlay.
            launch.ArgumentList.Add("launch");
            launch.ArgumentList.Add(LauncherPath);
        }
        else launch.ArgumentList.Add("-cef-enable-debugging");
        return launch;
    }
}
