using System.Diagnostics;
using System.IO;
using LuaToolsGui.Platform;

namespace LuaToolsGui.Services;

/// <summary>
/// Resolves the Steam install location (Linux): auto-detected from known layouts, or a user override.
/// </summary>
public class SteamService(SettingsService settings, IPlatformService platform)
{
    private static string SteamFlipperModule => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".local", "lib", "steamflipper", "32", "SteamFlipper.so");
    public bool HasSteamFlipper => OperatingSystem.IsLinux() && File.Exists(SteamFlipperModule);
    public bool HasSlsSteam
    {
        get
        {
            if (!OperatingSystem.IsLinux()) return false;
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local", "share", "SLSsteam");
            return File.Exists(Path.Combine(root, "path", "steam")) &&
                   File.Exists(Path.Combine(root, "SLSsteam.so"));
        }
    }
    public string? LastKeySyncError { get; private set; }

    /// <summary>Copy Lua depot keys into Steam's config before the native client starts.</summary>
    public bool PrepareDepotKeys()
    {
        LastKeySyncError = null;
        if (HasSlsSteam || !HasSteamFlipper || EffectivePath is not { } root) return true;
        var result = SteamFlipperKeySync.Sync(root, preview: false);
        LastKeySyncError = result.Error;
        return result.Success;
    }
    /// <summary>Steam path auto-detected (confirmed via launcher), or null.</summary>
    public string? AutoDetectedPath => platform.DetectSteamPath();

    /// <summary>The effective path: user override if set, otherwise the auto-detected one.</summary>
    public string? EffectivePath
    {
        get
        {
            string? overridePath = settings.SteamPathOverride;
            return !string.IsNullOrWhiteSpace(overridePath) ? Normalize(overridePath) : AutoDetectedPath;
        }
    }

    public bool IsOverridden => !string.IsNullOrWhiteSpace(settings.SteamPathOverride);

    /// <summary>
    /// The Steam client's UI language ("english", "schinese", "brazilian", ...), or null if unreadable.
    /// Linux: reads Steam's <c>config/config.vdf</c> (the "Language" value under "InstallConfigStore").
    /// </summary>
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
                // "Language" "english"  — scan key=value pairs, keep the FIRST hit.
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

    /// <summary>True when the effective path exists and contains the Steam launcher.</summary>
    public bool IsValid => EffectivePath is not null &&
        (File.Exists(Path.Combine(EffectivePath, "steam.sh")) || File.Exists(Path.Combine(EffectivePath, "steam")));

    public static string SteamExePathFor(string steamPath) => Path.Combine(steamPath, "steam.sh");

    /// <summary>Full path to config/stplug-in, or null if Steam isn't located.</summary>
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
        if (!IsSteamRunning() && !PrepareDepotKeys()) return false;
        if (HasSlsSteam)
        {
            try
            {
                var launcher = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".local", "share", "SLSsteam", "path", "steam");
                using var started = Process.Start(new ProcessStartInfo(launcher) { UseShellExecute = false });
                return started is not null;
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
