using System.IO;
using System.Diagnostics;
using LuaToolsGui.Platform;

namespace LuaToolsGui.Services;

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
        string? steam = new SteamService(new SettingsService(), platform).EffectivePath;
        output.WriteLine($"Steam root: {steam ?? "not found"}");
        output.WriteLine($"Steam running: {(platform.IsSteamRunning() ? "yes" : "no")}");

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string sls = Path.Combine(home, ".local", "share", "SLSsteam");
        bool launcher = File.Exists(Path.Combine(sls, "path", "steam"));
        bool module = File.Exists(Path.Combine(sls, "SLSsteam.so"));
        output.WriteLine($"SLSsteam launcher: {(launcher ? "present" : "missing")}");
        output.WriteLine($"SLSsteam module: {(module ? "present" : "missing")}");
        output.WriteLine($"Active Steam integration: {ActiveSteamIntegration()}");
        int? browserPort;
        try { browserPort = StandaloneOverlay.FindCdpPortAsync(CancellationToken.None).GetAwaiter().GetResult(); }
        catch { browserPort = null; }
        output.WriteLine($"Steam browser debugging: {(browserPort is { } port ? $"reachable on port {port}" : "unavailable")}");
        output.WriteLine($"Steam browser marker: {(steam is not null && File.Exists(Path.Combine(steam, OverlaySetup.BrowserMarker)) ? "present" : "missing")}");
        output.WriteLine($"Overlay autostart: {(OverlayAutoStart.IsEnabled() ? "enabled" : "disabled or not installed")}");
        bool overlayRunning = OverlayAutoStart.IsRunning();
        output.WriteLine($"Overlay service: {(overlayRunning ? "running" : "not running")}");
        if (!overlayRunning && OverlayAutoStart.IsEnabled())
            output.WriteLine("Overlay repair: luatools-linux --setup-overlay");
        output.WriteLine($"Steam Lua directory: {(steam is not null && Directory.Exists(Path.Combine(steam, "config", "stplug-in")) ? "present" : "missing")}");
        output.WriteLine($"LuaTools config: {AppPaths.DataDir}");
        output.WriteLine("These checks do not verify Steam account access or game installation.");
    }

    private static string ActiveSteamIntegration()
    {
        Process[] processes;
        try { processes = Process.GetProcessesByName("steam"); }
        catch { return "could not inspect Steam"; }
        bool found = false;
        bool unreadable = false;
        foreach (var process in processes)
        {
            using (process)
            {
                found = true;
                try
                {
                    foreach (string line in File.ReadLines($"/proc/{process.Id}/maps"))
                    {
                        if (line.Contains("SLSsteam.so", StringComparison.Ordinal)) return "SLSsteam loaded";
                        if (line.Contains("SteamFlipper.so", StringComparison.Ordinal)) return "SteamFlipper loaded";
                    }
                }
                catch (IOException) { unreadable = true; }
                catch (UnauthorizedAccessException) { unreadable = true; }
            }
        }
        return !found ? "Steam is not running" : unreadable ? "could not inspect Steam" : "no known module detected";
    }
}
