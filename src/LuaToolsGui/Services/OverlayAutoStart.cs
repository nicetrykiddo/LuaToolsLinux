using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LuaToolsGui.Services;

internal static class OverlayAutoStart
{
    private const string EntryName = "luatools-overlay.desktop";
    private const string PackageEntry = "/etc/xdg/autostart/luatools-overlay.desktop";
    private const string WatchUnit = "luatools-steam-session.path";
    private const string SessionUnit = "luatools-steam-session.service";
    private const string DisabledEntry = "[Desktop Entry]\nType=Application\nName=LuaTools overlay\nHidden=true\n";

    private static string UserEntry(string configRoot) => Path.Combine(configRoot, "autostart", EntryName);

    internal static bool IsDisabled(string? configRoot = null)
    {
        string path = UserEntry(configRoot ?? AppPaths.ConfigRoot);
        try
        {
            if (!File.Exists(path)) return false;
            bool desktop = false;
            foreach (string row in File.ReadLines(path))
            {
                string line = row.Trim();
                if (line.StartsWith('[')) desktop = line == "[Desktop Entry]";
                else if (desktop && line.Equals("Hidden=true", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return false;
    }

    internal static bool HasWatcher => WatcherInstalled(AppPaths.ConfigRoot,
        Environment.ProcessPath, PortableReleaseUpdate.RootPath,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), PackageEntry, "/usr/lib/systemd/user");

    internal static bool WatcherInstalled(string configRoot, string? executable, string portableRoot,
        string home, string packageEntry, string systemUnits)
    {
        static bool HasUnits(string dir) =>
            File.Exists(Path.Combine(dir, WatchUnit)) && File.Exists(Path.Combine(dir, SessionUnit));

        if (PortableReleaseUpdate.IsPortableInstall(executable, portableRoot))
            return File.Exists(Path.Combine(portableRoot, "install-portable.sh")) &&
                File.Exists(Path.Combine(home, ".local", "bin", "luatools-linux")) &&
                HasUnits(Path.Combine(configRoot, "systemd", "user"));
        return File.Exists(packageEntry) && HasUnits(systemUnits);
    }

    internal static bool IsEnabled(string? configRoot = null, bool? hasWatcher = null) =>
        (hasWatcher ?? HasWatcher) && !IsDisabled(configRoot);

    internal static void SetEnabled(bool enabled, string? configRoot = null, bool? hasWatcher = null)
    {
        string path = UserEntry(configRoot ?? AppPaths.ConfigRoot);
        if (enabled && !(hasWatcher ?? HasWatcher))
            throw new FileNotFoundException("Install the Arch package or run the portable installer to enable automatic overlay startup.");

        // Never delete a user's launcher or unrelated desktop settings during setup.
        bool currentlyEnabled = !IsDisabled(configRoot);
        if (currentlyEnabled != enabled)
        {
            if (new FileInfo(path).LinkTarget is not null)
                throw new IOException($"Startup is controlled by a symbolic link. Check {path}.");
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, DisabledEntry);
            }
            else if (enabled && File.ReadAllText(path) == DisabledEntry)
                File.Delete(path);
            else
            {
                var lines = File.ReadAllLines(path).ToList();
                int header = lines.FindIndex(line => line.Trim() == "[Desktop Entry]");
                if (header < 0) throw new IOException($"Check the desktop entry in {path}.");
                int index = lines.FindIndex(header + 1, line => line.TrimStart().StartsWith('['));
                if (index < 0) index = lines.Count;
                for (int i = index - 1; i > header; i--)
                    if (lines[i].TrimStart().StartsWith("Hidden=", StringComparison.OrdinalIgnoreCase))
                        lines.RemoveAt(i);
                lines.Insert(header + 1, enabled ? "Hidden=false" : "Hidden=true");
                File.WriteAllLines(path, lines);
            }
        }
        if (!enabled && configRoot is null && hasWatcher is null && OperatingSystem.IsLinux())
        {
            Systemctl("stop", WatchUnit, SessionUnit);
            StopRunning();
        }
    }

    // Restore only the browser opt-in marker; never restart Steam or change SLSsteam/depot settings.
    // The enabled switch is authoritative, so a user-disabled overlay remains untouched.
    internal static bool RepairBrowserMarker(SteamService steam, string? configRoot = null, bool? hasWatcher = null)
    {
        if (!OperatingSystem.IsLinux() || !IsEnabled(configRoot, hasWatcher)) return false;
        return OverlaySetup.EnsureBrowserMarker(steam);
    }

    // Called by both the GUI and the headless Steam-session entrypoints. A repaired
    // marker affects the next Steam launch; do not kill an active client to apply it.
    internal static void TryRepairEnabledBrowserMarker()
    {
        if (!OperatingSystem.IsLinux() || !IsEnabled()) return;
        try
        {
            var steam = new SteamService(new SettingsService(), new Platform.LinuxPlatformService());
            RepairBrowserMarker(steam);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine("Could not restore the Steam browser marker: " + ex.Message);
        }
    }

    internal static void StartIfEnabled()
    {
        if (!OperatingSystem.IsLinux() || !IsEnabled()) return;
        TryRepairEnabledBrowserMarker();
        if (!ActivateWatch())
            Console.Error.WriteLine("Could not activate the Steam-session watcher. Check the user systemd session.");
    }

    internal static bool ActivateWatch(bool restart = false)
    {
        if (!OperatingSystem.IsLinux() || !IsEnabled()) return false;
        if (!Systemctl("daemon-reload")) return false;
        // Portable users have no system-wide XDG login entry to start the watcher again.
        bool started = PortableReleaseUpdate.IsPortableInstall(Environment.ProcessPath)
            ? Systemctl("enable", "--now", WatchUnit)
            : Systemctl("start", WatchUnit);
        if (!started) return false;

        // Migrate a legacy login-started process and replace an outdated deployed process.
        if (restart || !IsSteamRunningForCurrentUser() ||
            RunningOverlayIds().Any(IsFromPreviousInstall))
        {
            if (!Systemctl("stop", SessionUnit) || !StopRunning()) return false;
        }
        // The path unit handles future starts; reconcile an existing session immediately.
        return !IsSteamRunningForCurrentUser() || IsRunning() ||
            Systemctl("start", "--no-block", SessionUnit);
    }

    internal static bool IsWatchActive() => OperatingSystem.IsLinux() &&
        Systemctl("is-active", "--quiet", WatchUnit);

    private static bool Systemctl(params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo("systemctl") { UseShellExecute = false, CreateNoWindow = true };
            info.ArgumentList.Add("--user");
            foreach (string arg in args) info.ArgumentList.Add(arg);
            using var process = Process.Start(info);
            if (process is null) return false;
            if (!process.WaitForExit(5000))
            {
                try { process.Kill(); } catch { }
                return false;
            }
            return process.ExitCode == 0;
        }
        catch { return false; }
    }

    internal static bool IsSteamRunningForCurrentUser()
    {
        Process[] processes;
        try { processes = Process.GetProcessesByName("steam"); }
        catch { return false; }
        bool found = false;
        foreach (var process in processes)
        {
            using (process)
            {
                try
                {
                    if (!process.HasExited && IsOwnedByCurrentUser($"/proc/{process.Id}"))
                        found = true;
                }
                catch (InvalidOperationException) { }
            }
        }
        return found;
    }

    internal static bool IsOverlayCommandLine(string[] args)
    {
        if (args.Length < 2 || !args.Contains("--overlay-service", StringComparer.Ordinal))
            return false;
        return args.Any(arg =>
        {
            string file = Path.GetFileName(arg);
            return file is "luatools-linux" or "LuaTools" or "LuaTools.dll" or
                       "LuaToolsGui" or "LuaToolsGui.dll"
                || arg.EndsWith("/LuaToolsGui.dll", StringComparison.Ordinal);
        });
    }

    [DllImport("libc")]
    private static extern uint getuid();

    private static bool IsOwnedByCurrentUser(string procDir)
    {
        try
        {
            string? uid = File.ReadLines(Path.Combine(procDir, "status"))
                .FirstOrDefault(line => line.StartsWith("Uid:", StringComparison.Ordinal));
            if (uid is null) return false;
            string? owner = uid[4..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault();
            return uint.TryParse(owner, out var value) && value == getuid();
        }
        catch { return false; }
    }

    internal static bool IsRunning() => RunningOverlayIds().Any();

    private static IEnumerable<int> RunningOverlayIds()
    {
        if (!OperatingSystem.IsLinux()) yield break;
        foreach (string entry in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(entry), out int pid) || pid == Environment.ProcessId ||
                !IsOwnedByCurrentUser(entry))
                continue;
            string[] args;
            try { args = File.ReadAllText(Path.Combine(entry, "cmdline")).Split('\0',
                StringSplitOptions.RemoveEmptyEntries); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            if (IsOverlayCommandLine(args)) yield return pid;
        }
    }

    private static bool IsFromPreviousInstall(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            var deployed = typeof(Program).Assembly.Location;
            if (!File.Exists(deployed)) return false;
            return process.StartTime.ToUniversalTime() <
                File.GetLastWriteTimeUtc(deployed).AddSeconds(-2);
        }
        catch { return false; }
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int kill(int pid, int signal);

    internal static bool StopRunning()
    {
        if (!OperatingSystem.IsLinux()) return true;
        foreach (int pid in RunningOverlayIds())
        {
            if (kill(pid, 15) != 0) return false;
            try
            {
                using var process = Process.GetProcessById(pid);
                if (!process.WaitForExit(4000)) return false;
            }
            catch (ArgumentException) { /* already exited */ }
            catch (InvalidOperationException) { /* already exited */ }
        }
        return !RunningOverlayIds().Any();
    }

    internal static bool Restart(string? exe) =>
        StopRunning() && Start(exe);

    internal static bool Start(string? exe)
    {
        if (exe is null) return false;
        try
        {
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
            if (Path.GetFileName(exe) == "dotnet")
                start.ArgumentList.Add(typeof(Program).Assembly.Location);
            start.ArgumentList.Add("--overlay-service");
            start.ArgumentList.Add("--steam-session");
            using var process = Process.Start(start);
            return process is not null;
        }
        catch { return false; }
    }
}
