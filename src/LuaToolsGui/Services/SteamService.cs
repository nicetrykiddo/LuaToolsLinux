using System.Diagnostics;
using System.IO;
using LuaToolsGui.Platform;

namespace LuaToolsGui.Services;

public class SteamService(SettingsService settings, IPlatformService platform)
{
    public bool HasSlsSteam => NativeSlsInstallation.Find() is not null;
    public string? AutoDetectedPath => platform.DetectSteamPath();

    public string? EffectivePath
    {
        get
        {
            string? overridePath = settings.SteamPathOverride;
            return !string.IsNullOrWhiteSpace(overridePath) ? Normalize(overridePath) : AutoDetectedPath;
        }
    }

    public bool IsOverridden => !string.IsNullOrWhiteSpace(settings.SteamPathOverride);

    public static string? SteamLanguage
    {
        get
        {
            try
            {
                string? common = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string home = string.IsNullOrWhiteSpace(common) ? common! : common;
                string steamRoot =
                    File.Exists(Path.Combine(home, ".local", "share", "Steam", "steam.sh"))
                        ? Path.Combine(home, ".local", "share", "Steam")
                        : Path.Combine(home, ".steam", "steam");

                string vdf = Path.Combine(steamRoot, "config", "config.vdf");
                if (!File.Exists(vdf)) return null;

                string text = File.ReadAllText(vdf);
                int idx = text.IndexOf("\"Language\"", StringComparison.OrdinalIgnoreCase);
                if (idx < 0) return null;
                int quote = text.IndexOf('"', idx + "\"Language\"".Length);
                if (quote < 0) return null;
                int close = text.IndexOf('"', quote + 1);
                if (close < 0) return null;
                string lang = text[(quote + 1)..close];
                return string.IsNullOrWhiteSpace(lang) ? null : lang.Trim().ToLowerInvariant();
            }
            catch { return null; }
        }
    }

    public bool IsValid => EffectivePath is not null &&
        (File.Exists(Path.Combine(EffectivePath, "steam.sh")) || File.Exists(Path.Combine(EffectivePath, "steam")));

    public static string SteamExePathFor(string steamPath) => Path.Combine(steamPath, "steam.sh");

    public string? StPlugInDir =>
        EffectivePath is { } p ? Path.Combine(p, "config", "stplug-in") : null;

    public string? DepotCacheDir =>
        EffectivePath is { } p ? Path.Combine(p, "depotcache") : null;

    public string? LegacyDepotCacheDir =>
        EffectivePath is { } p ? Path.Combine(p, "config", "depotcache") : null;

    public static void OpenUrl(string url) =>
        new LinuxPlatformService().OpenUrl(url);

    public static bool RevealInExplorer(string filePath) =>
        new LinuxPlatformService().RevealInFileManager(filePath);

    public static bool ShowInExplorer(string? path) =>
        new LinuxPlatformService().ShowInExplorer(path);

    public static bool CopyToClipboard(string? text) =>
        new LinuxPlatformService().CopyToClipboard(text);

    public static bool IsSteamRunning() =>
        new LinuxPlatformService().IsSteamRunning();

    public void StopSteam() => platform.StopSteam();

    public bool StartSteam()
    {
        string? path = EffectivePath;
        if (path is null) return false;
        if (NativeSlsInstallation.Find() is { } native)
        {
            try
            {
                if (IsSteamRunning()) return true;
                using var started = Process.Start(native.BuildLaunchInfo());
                if (started is null) return false;
                if (started.WaitForExit(8000)) return started.ExitCode == 0;
                return true;
            }
            catch { return false; }
        }
        return platform.StartSteam(path);
    }

    public bool RestartSteam()
    {
        StopSteam();
        return StartSteam();
    }

    private static string Normalize(string path)
    {
        try { return Path.GetFullPath(path.Trim()); }
        catch { return path.Trim(); }
    }
}
