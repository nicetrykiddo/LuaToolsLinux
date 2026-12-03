using System.Diagnostics;

namespace LuaToolsLinux;

internal sealed record LinuxIntegration(string Name, bool Installed, string Path);

internal static class IntegrationProbe
{
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static IReadOnlyList<LinuxIntegration> Check(string steam)
    {
        return
        [
            new("SteamFlipper", File.Exists(Path.Combine(Home, ".local", "lib", "steamflipper", "32", "SteamFlipper.so")),
                Path.Combine(Home, ".local", "lib", "steamflipper", "32", "SteamFlipper.so")),
            new("SLSsteam", File.Exists(Path.Combine(Home, ".local", "share", "SLSsteam", "SLSsteam.so")),
                Path.Combine(Home, ".local", "share", "SLSsteam", "SLSsteam.so")),
            new("ACCELA", Directory.Exists(Path.Combine(Home, ".local", "share", "ACCELA")) ||
                Directory.Exists(Path.Combine(Home, "accela")), Path.Combine(Home, ".local", "share", "ACCELA")),
            new("Millennium", File.Exists("/usr/lib/millennium/libmillennium_x86.so") ||
                Directory.Exists(Path.Combine(steam, "plugins")), "/usr/lib/millennium/libmillennium_x86.so")
        ];
    }

    public static bool SteamRunning()
    {
        try
        {
            using var processes = Process.GetProcessesByName("steam").AsEnumerable().GetEnumerator();
            return processes.MoveNext();
        }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            return true;
        }
    }
}
