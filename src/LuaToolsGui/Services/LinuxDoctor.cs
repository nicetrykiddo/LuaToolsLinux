using System.IO;
using System.Diagnostics;
using System.Linq;
using LuaToolsGui.Platform;

namespace LuaToolsGui.Services;

internal static class LinuxDoctor
{
    internal static void Print(TextWriter output)
    {
        output.WriteLine($"LuaTools {typeof(Program).Assembly.GetName().Version}");
        if (!OperatingSystem.IsLinux())
        {
            output.WriteLine("Platform: this diagnostic is for Linux.");
            return;
        }

        var platform = new LinuxPlatformService();
        string? steam = new SteamService(new SettingsService(), platform).EffectivePath;
        output.WriteLine($"Steam root: {steam ?? "not found"}");
        output.WriteLine($"Steam running: {(platform.IsSteamRunning() ? "yes" : "no")}");

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string sls = Path.Combine(home, ".local", "share", "SLSsteam");
        bool launcher = File.Exists(Path.Combine(sls, "path", "steam"));
        bool module = File.Exists(Path.Combine(sls, "SLSsteam.so"));
        output.WriteLine($"SLSsteam launcher: {(launcher ? "present" : "missing")}");
        output.WriteLine($"SLSsteam module: {(module ? "present" : "missing")}");
        output.WriteLine($"Active Steam integration: {ActiveSteamIntegration()}");
        int? browserPort;
        try { browserPort = StandaloneOverlay.FindCdpPortAsync(CancellationToken.None).GetAwaiter().GetResult(); }
        catch { browserPort = null; }
        output.WriteLine($"Steam browser debugging: {(browserPort is { } port ? $"reachable on port {port}" : "unavailable")}");
        output.WriteLine($"Steam browser marker: {(steam is not null && File.Exists(Path.Combine(steam, OverlaySetup.BrowserMarker)) ? "present" : "missing")}");
        output.WriteLine($"Overlay autostart: {(OverlayAutoStart.IsEnabled() ? "enabled" : "disabled or not installed")}");
        output.WriteLine($"Steam session watcher: {(OverlayAutoStart.IsWatchActive() ? "active" : "inactive")}");
        bool overlayRunning = OverlayAutoStart.IsRunning();
        output.WriteLine($"Overlay service: {(overlayRunning ? "running" : "not running")}");
        if (!overlayRunning && OverlayAutoStart.IsEnabled() && platform.IsSteamRunning())
            output.WriteLine("Overlay repair: luatools-linux --setup-overlay");
        if (!overlayRunning && !platform.IsSteamRunning())
            output.WriteLine("Overlay is idle while Steam is closed.");
        output.WriteLine($"Steam Lua directory: {(steam is not null && Directory.Exists(Path.Combine(steam, "config", "stplug-in")) ? "present" : "missing")}");
        output.WriteLine($"LuaTools config: {AppPaths.DataDir}");
        output.WriteLine($"SLSsteam config: {SlsConfigStatus()}");
        output.WriteLine("These checks do not verify download completion or game launch.");
    }

    internal static void PrintApp(TextWriter output, long appId)
    {
        if (!OperatingSystem.IsLinux())
        {
            output.WriteLine("Platform: this diagnostic is for Linux.");
            return;
        }

        output.WriteLine($"Steam App ID: {appId}");
        var steam = new SteamService(
            new SettingsService(AppPaths.ConfigRoot, preserveCorrupt: false), new LinuxPlatformService());
        if (steam.EffectivePath is null)
        {
            output.WriteLine("Steam location: not found. Check the Steam path in Settings.");
            return;
        }

        var game = StandaloneOverlay.ReadGames(steam, new SteamLibraryService(steam), new LuaVault(steam))
            .FirstOrDefault(game => game.AppId == appId);
        if (game is null)
        {
            output.WriteLine("Lua metadata: not imported.");
            output.WriteLine("Steam install: no local appmanifest was found for this app.");
            return;
        }

        string metadataState = game switch
        {
            { LuaImported: false } => "not imported",
            { LuaParsed: true } => "imported",
            _ => "unreadable",
        };
        output.WriteLine($"Lua metadata: {metadataState}.");
        output.WriteLine($"Steam install: {game.SteamInstallState}.");
        if (game.BytesToDownload > 0)
            output.WriteLine($"Download: {game.BytesDownloaded} of {game.BytesToDownload} bytes.");
        output.WriteLine($"Pinned depot manifests: {game.ValidPinnedManifests} verified out of {game.PinnedManifests}.");
        if (game.HasVersionMismatch)
            foreach (var depot in game.Depots.Where(depot => depot.HasVersionMismatch))
                output.WriteLine($"Depot {depot.DepotId} has manifest {depot.InstalledManifest} installed and {depot.LuaManifest} selected.");
        foreach (var depot in game.Depots.Where(depot => depot.CacheState is "Missing" or "Invalid"))
            output.WriteLine($"Depot {depot.DepotId}, manifest {depot.CacheManifest}: {depot.CacheState}.");
        output.WriteLine($"Stored builds: {game.SavedBuilds?.Length ?? 0}.");
        output.WriteLine($"Recorded fixes: {game.Fixes.Length}.");
    }

    private static string SlsConfigStatus()
    {
        string path = SlsManifestPinSync.ConfigPath;
        try
        {
            if (!File.Exists(path)) return "missing";
            string text = File.ReadAllText(path);
            try
            {
                SlsYamlValidation.Validate(text);
                return "valid";
            }
            catch (InvalidDataException ex)
            {
                string normalized = SlsYamlValidation.NormalizeKnownListIndentation(text);
                if (normalized != text)
                {
                    try
                    {
                        SlsYamlValidation.Validate(normalized);
                        return "invalid (list indentation can be repaired)";
                    }
                    catch (InvalidDataException) { }
                }
                return "invalid (" + ex.Message + ")";
            }
        }
        catch (IOException) { return "unreadable"; }
        catch (UnauthorizedAccessException) { return "permission denied"; }
    }

    private static string ActiveSteamIntegration()
    {
        Process[] processes;
        try
        {
            // Modern Steam runs both 32-bit launcher processes and 64-bit UI helpers.
            // Checking only 'steam' can miss a 64-bit module loaded in a helper.
            processes = Process.GetProcessesByName("steam")
                .Concat(Process.GetProcessesByName("steamwebhelper")).ToArray();
        }
        catch { return "could not inspect Steam"; }
        bool found = false;
        bool unreadable = false;
        foreach (var process in processes)
        {
            using (process)
            {
                found = true;
                try
                {
                    foreach (string line in File.ReadLines($"/proc/{process.Id}/maps"))
                    {
                        if (line.Contains("SLSsteam.so", StringComparison.Ordinal)) return "SLSsteam loaded";
                        if (line.Contains("SteamFlipper.so", StringComparison.Ordinal)) return "SteamFlipper loaded";
                    }
                }
                catch (IOException) { unreadable = true; }
                catch (UnauthorizedAccessException) { unreadable = true; }
            }
        }
        return !found ? "Steam is not running" : unreadable ? "could not inspect all Steam processes" : "no known module detected in Steam or steamwebhelper processes";
    }
}
