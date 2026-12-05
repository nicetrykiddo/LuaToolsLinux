using System.Diagnostics;

namespace LuaToolsGui.Services;

/// <summary>
/// Check the existing Steam session without stopping or restarting it. A successful
/// process launch alone does not prove that the native Steam integration is loaded.
/// </summary>
internal static class SteamSessionPreflight
{
    internal enum HookState { NotRunning, Loaded, Missing, Unknown }

    internal static bool HasHook(string maps) =>
        maps.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Any(line => line.Contains("/SLSsteam.so", StringComparison.Ordinal));

    internal static HookState Inspect()
    {
        if (!OperatingSystem.IsLinux()) return HookState.Unknown;
        Process[] processes;
        try { processes = Process.GetProcessesByName("steam"); }
        catch { return HookState.Unknown; }
        if (processes.Length == 0) return HookState.NotRunning;

        bool inspected = false;
        bool unreadable = false;
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    string maps = File.ReadAllText($"/proc/{process.Id}/maps");
                    inspected = true;
                    if (HasHook(maps)) return HookState.Loaded;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    unreadable = true;
                }
            }
        }
        finally { foreach (var process in processes) process.Dispose(); }
        return inspected && !unreadable ? HookState.Missing : HookState.Unknown;
    }

    internal static string? Explain(HookState state) => state switch
    {
        HookState.Missing =>
            "Steam is running without its native integration hook. Close Steam normally, then start it through the configured Steam launcher before retrying. No installation was attempted.",
        HookState.NotRunning =>
            "Steam is not running. Start Steam through the configured launcher, then retry.",
        _ => null,
    };

    internal static async Task<string?> EnsureAsync(SteamService steam, CancellationToken ct)
    {
        if (!OperatingSystem.IsLinux() || !steam.HasSlsSteam) return null;

        var current = Inspect();
        if (current == HookState.Missing) return Explain(current);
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
            current = Inspect();
            if (current == HookState.Loaded) return null;
            if (current == HookState.Unknown && SteamService.IsSteamRunning()) return null;
        }
        return Explain(current) ?? "Steam did not become ready. Confirm it opened, then retry.";
    }
}
