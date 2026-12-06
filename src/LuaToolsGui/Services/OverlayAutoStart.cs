using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LuaToolsGui.Services;

internal static class OverlayAutoStart
{
    private const string EntryName = "luatools-overlay.desktop";
    private const string PackageEntry = "/etc/xdg/autostart/luatools-overlay.desktop";
    private const string WatchUnit = "luatools-steam-session.path";
    private const string SessionUnit = "luatools-steam-session.service";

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
            if (configRoot is null && packageEntry is null && OperatingSystem.IsLinux())
            {
                Systemctl("stop", WatchUnit, SessionUnit);
                StopRunning();
            }
        }
    }

    internal static void StartIfEnabled()
    {
        if (OperatingSystem.IsLinux() && IsEnabled() && !ActivateWatch())
            Console.Error.WriteLine("Could not activate the Steam-session watcher. Check the user systemd session.");
    }

    internal static bool ActivateWatch(bool restart = false)
    {
        if (!OperatingSystem.IsLinux() || !IsEnabled()) return false;
        if (!Systemctl("daemon-reload") || !Systemctl("start", WatchUnit)) return false;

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
            using var process = Process.Start(start);
            return process is not null;
        }
        catch { return false; }
    }
}
