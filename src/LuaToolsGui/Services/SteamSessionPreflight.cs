using System.Diagnostics;

namespace LuaToolsGui.Services;

/// <summary>
/// Check the existing Steam session without stopping or restarting it. A successful
/// process launch alone does not prove that the native Steam integration is loaded.
/// </summary>
internal static class SteamSessionPreflight
{
    internal enum HookState { NotRunning, Loaded, Missing, MissingCloud, Unknown }

    internal static bool HasHook(string maps) =>
        maps.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Any(line => line.Contains("/SLSsteam.so", StringComparison.Ordinal));

    internal static bool HasCloudHook(string maps) =>
        maps.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Any(line => line.Contains("/cloud_redirect.so", StringComparison.Ordinal));

    internal static HookState Inspect(bool requireCloudRedirect = false)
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
                    inspected = true;
                    slsLoaded |= HasHook(maps);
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
            "Steam is running without its native integration hook. Close Steam normally, then start it through the configured Steam launcher before retrying. No installation was attempted.",
        HookState.NotRunning =>
            "Steam is not running. Start Steam through the configured launcher, then retry.",
        HookState.MissingCloud =>
            "Steam is running without CloudRedirect loaded. Close Steam normally and start it using the configured STM launcher. Check 'stm cloud ready' before retrying; no installation was attempted.",
        _ => null,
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

    internal static async Task<string?> EnsureAsync(SteamService steam, CancellationToken ct)
    {
        if (!OperatingSystem.IsLinux() || !steam.HasSlsSteam) return null;

        // STM's native install path requires its CloudRedirect save hook, even
        // when the AceSLS hook is already present. Test the running process, not
        // just the .so on disk, or the installer fails later with exit code 2.
        bool requireCloudRedirect = CloudRedirectInstalled();
        var current = Inspect(requireCloudRedirect);
        // An already running session must have both hooks when STM needs
        // CloudRedirect. MissingCloud is a failure, not a ready session.
        if (current is HookState.Missing or HookState.MissingCloud)
            return Explain(current);
        if (current == HookState.Unknown)
            return "Could not verify the running Steam integration hooks. Check Steam setup before retrying.";
        if (current != HookState.NotRunning) return null;

        // No running Steam to disrupt: it is safe to use LuaTools' hook-aware
        // launcher here. Never automatically restart an existing Steam session.
        bool started;
        try { started = await Task.Run(steam.StartSteam, ct); }
        catch (OperationCanceledException) { throw; }
        catch { return "Steam could not be launched. Start it normally and retry."; }
        if (!started) return "The configured Steam launcher failed. Open Steam and retry.";

        for (int attempt = 0; attempt < 40; attempt++)
        {
            await Task.Delay(500, ct);
            current = Inspect(requireCloudRedirect);
            if (current == HookState.Loaded) return null;
            // Unknown hook state cannot prove the background Steam launcher
            // finished configuring the running process.
            if (current == HookState.Unknown && !SteamService.IsSteamRunning()) continue;
        }
        return Explain(current) ?? "Steam did not become ready. Confirm it opened, then retry.";
    }
}
