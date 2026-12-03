using System.IO;
using LuaToolsGui.Platform;

namespace LuaToolsGui.Services;

/// <summary>Read-only checks for the installed Linux desktop and Steam environment.</summary>
internal static class LinuxDoctor
{
    internal static void Print(TextWriter output)
    {
        output.WriteLine($"LuaTools {typeof(Program).Assembly.GetName().Version}");
        if (!OperatingSystem.IsLinux())
        {
            output.WriteLine("Platform: this diagnostic is for Linux.");
            return;
        }

        var platform = new LinuxPlatformService();
        string? steam = platform.DetectSteamPath();
        output.WriteLine($"Steam root: {steam ?? "not found"}");
        output.WriteLine($"Steam running: {(platform.IsSteamRunning() ? "yes" : "no")}");

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string sls = Path.Combine(home, ".local", "share", "SLSsteam");
        bool launcher = File.Exists(Path.Combine(sls, "path", "steam"));
        bool module = File.Exists(Path.Combine(sls, "SLSsteam.so"));
        output.WriteLine($"SLSsteam launcher: {(launcher ? "present" : "missing")}");
        output.WriteLine($"SLSsteam module: {(module ? "present" : "missing")}");
        output.WriteLine($"Steam Lua directory: {(steam is not null && Directory.Exists(Path.Combine(steam, "config", "stplug-in")) ? "present" : "missing")}");
        output.WriteLine($"LuaTools config: {AppPaths.DataDir}");
        output.WriteLine("These file checks do not verify Steam account access or a running integration.");
    }
}
