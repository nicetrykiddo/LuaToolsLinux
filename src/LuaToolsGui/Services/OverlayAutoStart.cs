using System.Diagnostics;
using System.Runtime.InteropServices;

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
        // After a package upgrade, a previous LuaTools host may still own the mutex
        // and keep injecting the removed popup from its old in-memory script.
        // Do not interrupt an up-to-date host whenever the desktop window opens.
        if (RunningOverlayIds().Any(id => IsFromPreviousInstall(id)))
            Restart(exe);
        else Start(exe);
    }

    /// <summary>
    /// Match only our own --overlay-service command line, never Steam, its renderer,
    /// or an unrelated process. /proc is used only on Linux.
    /// </summary>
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

    /// <summary>Send SIGTERM and allow the host to cancel downloads and dispose CEF sockets.</summary>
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
