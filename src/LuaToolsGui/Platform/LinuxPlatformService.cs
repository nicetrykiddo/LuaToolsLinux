using System.Diagnostics;

namespace LuaToolsGui.Platform;

/// <summary>
/// Linux implementation of <see cref="IPlatformService"/>: XDG base dirs, xdg-open/xdg-mime,
/// native Steam process handling and a linux.desktop protocol registration. No root required.
/// </summary>
public sealed class LinuxPlatformService : IPlatformService
{
    public string AppDataDir { get; }
    public string TempDir { get; }
    public string SystemDir => "/usr/share";

    public LinuxPlatformService()
    {
        AppDataDir = global::LuaToolsGui.Services.AppPaths.DataDir;

        string? xdgCache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        TempDir = string.IsNullOrEmpty(xdgCache) || !Path.IsPathRooted(xdgCache)
            ? Path.Combine(Path.GetTempPath(), "LuaToolsGui")
            : Path.Combine(xdgCache, "LuaToolsGui");
    }

    public string SteamExeName =>
        File.Exists(Path.Combine(DetectSteamPath() ?? "", "steam.sh"))
            ? "steam.sh"
            : (File.Exists(Path.Combine(DetectSteamPath() ?? "", "steam"))
                ? "steam"
                : "steam.sh");

    /// <summary>
    /// Likely Linux Steam roots, in priority order. A root must actually contain the Steam launcher.
    /// </summary>
    private static readonly string[] CandidateSteamPaths =
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "Steam"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".steam", "steam"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"),
        "/var/lib/flatpak/app/com.valvesoftware.Steam/current/active/files/steam",
    ];

    public string? DetectSteamPath()
    {
        // User environment first, then the known layout. Check both launcher names directly so this
        // never recurses through SteamExeName.
        foreach (string candidate in CandidateSteamPaths)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            if (File.Exists(Path.Combine(candidate, "steam.sh")) || File.Exists(Path.Combine(candidate, "steam")))
                return candidate;
        }

        // Also honor the STEAM_HOME hint for unusual installs.
        string? env = Environment.GetEnvironmentVariable("STEAM_HOME");
        if (!string.IsNullOrWhiteSpace(env) &&
            (File.Exists(Path.Combine(env, "steam.sh")) || File.Exists(Path.Combine(env, "steam"))))
        {
            return env;
        }

        return null;
    }

    public void RegisterProtocol(string scheme, string exePath)
    {
        try
        {
            // Desktop file + mimeapps registration via xdg-utils.
            string appsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "applications");
            Directory.CreateDirectory(appsDir);
            string desktopFile = Path.Combine(appsDir, $"{scheme}.desktop");
            string icon = Path.GetFullPath(IconPath);

            string contents =
                $"[Desktop Entry]\n" +
                $"Type=Application\n" +
                $"Name={scheme}\n" +
                $"Exec=\"{exePath}\" %u\n" +
                $"MimeType=x-scheme-handler/{scheme};\n" +
                $"Icon={icon}\n" +
                $"NoDisplay=true\n";
            File.WriteAllText(desktopFile, contents);

            var psi = new ProcessStartInfo("xdg-mime")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add("default");
            psi.ArgumentList.Add($"{scheme}.desktop");
            psi.ArgumentList.Add($"x-scheme-handler/{scheme}");
            Process.Start(psi)?.WaitForExit(5000);
        }
        catch { /* best effort */ }
    }

    /// <summary>Path to an icon for the .desktop entry, resolved at runtime.</summary>
    private static string IconPath =>
        Path.Combine(AppContext.BaseDirectory, "Assets", "icon.png");

    public void OpenUrl(string url)
    {
        try
        {
            var psi = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
            psi.ArgumentList.Add(url);
            Process.Start(psi);
        }
        catch { }
    }

    public bool RevealInFileManager(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            if (File.Exists(path))
            {
                string? parent = Path.GetDirectoryName(path);
                if (parent is null) return false;
                var psi = new ProcessStartInfo("dbus-send") { UseShellExecute = false };
                psi.ArgumentList.Add("--session");
                psi.ArgumentList.Add("--dest=org.freedesktop.FileManager1");
                psi.ArgumentList.Add("/org/freedesktop/FileManager1");
                psi.ArgumentList.Add("org.freedesktop.FileManager1.ShowItems");
                psi.ArgumentList.Add($"[\"{path}\"]");
                psi.ArgumentList.Add("\"\"");
                Process.Start(psi);
                return true;
            }
            if (Directory.Exists(path))
                return ShowFolder(path);
            return false;
        }
        catch { return false; }
    }

    public bool ShowFolder(string path)
    {
        if (!Directory.Exists(path)) return false;
        try
        {
            var psi = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
            psi.ArgumentList.Add(path);
            Process.Start(psi);
            return true;
        }
        catch { return false; }
    }

    public bool ShowInExplorer(string? path) =>
        !string.IsNullOrWhiteSpace(path) && (RevealInFileManager(path) || ShowFolder(path));

    public bool CopyToClipboard(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        try
        {
            // Prefer wl-copy (Wayland) then xclip (X11); a failure on one just returns false.
            return TryRun("wl-copy", text) || TryRun("xclip", text);
        }
        catch { return false; }
    }

    private static bool TryRun(string tool, string text)
    {
        try
        {
            var psi = new ProcessStartInfo(tool)
            {
                RedirectStandardInput = true,
                UseShellExecute = false,
            };
            var proc = Process.Start(psi);
            if (proc is null) return false;
            proc.StandardInput.Write(text);
            proc.StandardInput.Close();
            proc.WaitForExit(3000);
            return proc.ExitCode == 0;
        }
        catch { return false; }
    }

    public bool IsSteamRunning()
    {
        try { return Process.GetProcessesByName("steam").Length > 0; }
        catch { return false; }
    }

    public void StopSteam()
    {
        if (!IsSteamRunning()) return;
        var request = new ProcessStartInfo("steam") { UseShellExecute = false };
        request.ArgumentList.Add("-shutdown");
        using var shutdown = Process.Start(request);
        if (shutdown is not null && !shutdown.WaitForExit(5000))
            try { shutdown.Kill(); } catch { }
        var until = DateTime.UtcNow.AddSeconds(15);
        while (IsSteamRunning() && DateTime.UtcNow < until) Thread.Sleep(250);
        if (IsSteamRunning())
            throw new IOException("Steam did not close. Close it manually and retry.");
    }

    public bool StartSteam(string steamRoot)
    {
        if (!Directory.Exists(steamRoot)) return false;
        string launcher = Path.Combine(steamRoot, SteamExeName);
        if (!File.Exists(launcher)) return false;
        try
        {
            var psi = new ProcessStartInfo(launcher) { UseShellExecute = false };
            Process.Start(psi);
            return true;
        }
        catch { return false; }
    }
}
