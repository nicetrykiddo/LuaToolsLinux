using System.Diagnostics;

namespace LuaToolsGui.Services;

internal static class SteamSessionPreflight
{
    internal enum HookState { NotRunning, Loaded, Missing, MissingCloud, Unknown }

    internal static bool HasHook(string maps) =>
        HasMappedModule(maps, "SLSsteam.so") || HasMappedModule(maps, "libSLSsteam.so");

    internal static bool HasCloudHook(string maps) => HasMappedModule(maps, "cloud_redirect.so");

    // Modern Steam uses multiple processes named "steam". A hook merely mapped
    // in a launcher is NOT evidence that the actual content client is hooked.
    internal static bool IsHookedContentClient(string maps, string? expectedModulePath = null) =>
        HasMappedModule(maps, "steamclient.so") &&
        (expectedModulePath is null
            ? HasHook(maps)
            : HasMappedModule(maps, Path.GetFileName(expectedModulePath), expectedModulePath));

    internal static bool HasMappedModule(string maps, string fileName, string? expectedPath = null)
    {
        foreach (var line in maps.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            int slash = line.IndexOf('/');
            if (slash < 0) continue;
            ReadOnlySpan<char> path = line.AsSpan(slash).TrimEnd();
            const string deleted = " (deleted)";
            if (path.EndsWith(deleted, StringComparison.Ordinal))
            {
                if (expectedPath is not null) continue;
                path = path[..^deleted.Length];
            }
            if (expectedPath is not null ? path.Equals(expectedPath, StringComparison.Ordinal)
                : Path.GetFileName(path).Equals(fileName, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    internal static HookState Inspect(bool requireCloudRedirect = false, string? expectedModulePath = null)
    {
        if (!OperatingSystem.IsLinux()) return HookState.Unknown;
        Process[] processes;
        try { processes = Process.GetProcessesByName("steam"); }
        catch { return HookState.Unknown; }
        if (processes.Length == 0) return HookState.NotRunning;

        bool inspected = false;
        bool unreadable = false;
        bool slsLoaded = false;
        bool cloudLoaded = false;
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    string maps = File.ReadAllText($"/proc/{process.Id}/maps");
                    if (!HasMappedModule(maps, "steamclient.so")) continue;
                    inspected = true;
                    slsLoaded |= IsHookedContentClient(maps, expectedModulePath);
                    cloudLoaded |= HasCloudHook(maps);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    unreadable = true;
                }
            }
        }
        finally { foreach (var process in processes) process.Dispose(); }
        if (slsLoaded && (!requireCloudRedirect || cloudLoaded)) return HookState.Loaded;
        if (slsLoaded && requireCloudRedirect && !cloudLoaded && !unreadable)
            return HookState.MissingCloud;
        return inspected && !unreadable ? HookState.Missing : HookState.Unknown;
    }

    internal static string? Explain(HookState state) => state switch
    {
        HookState.Missing =>
            "Steam is running without SLSsteam loaded. Close Steam normally, launch it with the SLSsteam wrapper, and retry. No installation was attempted.",
        HookState.NotRunning =>
            "Steam is not running. Start it with the configured SLSsteam launcher and retry.",
        HookState.MissingCloud =>
            "Steam is running without CloudRedirect loaded. Relaunch with the configured CloudRedirect wrapper if cloud saves are required. No installation was attempted.",
        _ => null
    };

    internal static bool CloudRedirectInstalled()
    {
        if (!OperatingSystem.IsLinux()) return false;
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string? xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        string root = !string.IsNullOrWhiteSpace(xdg) && Path.IsPathFullyQualified(xdg)
            ? xdg : Path.Combine(home, ".local", "share");
        string dir = Path.Combine(root, "CloudRedirect");
        return File.Exists(Path.Combine(dir, "x86_64", "cloud_redirect.so")) ||
            File.Exists(Path.Combine(dir, "cloud_redirect.so"));
    }

    internal static async Task<string?> EnsureSlsAsync(SteamService steam, CancellationToken ct)
    {
        if (!OperatingSystem.IsLinux()) return "SLSsteam requires Linux.";

        HookState state = Inspect();
        if (state == HookState.Loaded) return null;
        if (!steam.HasSlsSteam) return "SLSsteam is not configured on this Linux system.";
        if (state == HookState.Missing) return Explain(state);
        if (state == HookState.Unknown)
            return "The running Steam integration could not be verified. Check SLSsteam and retry.";

        bool started;
        try { started = await Task.Run(steam.StartSteam, ct); }
        catch (OperationCanceledException) { throw; }
        catch { return "Could not launch Steam through SLSsteam."; }
        if (!started) return "The SLSsteam launcher failed to start Steam.";

        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
            state = Inspect();
            if (state == HookState.Loaded) return null;
        }
        return Explain(state) ?? "Steam did not report SLSsteam loaded. Check its launcher and restart Steam.";
    }

    internal static Task<string?> EnsureAsync(SteamService steam, CancellationToken ct) =>
        EnsureSlsAsync(steam, ct);
}
