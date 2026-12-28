using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using LuaToolsGui.Platform;

namespace LuaToolsGui.Services;

internal static class LinuxDoctor
{
    internal static void Print(TextWriter output)
    {
        var assembly = typeof(Program).Assembly;
        output.WriteLine($"LuaTools {assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? assembly.GetName().Version?.ToString()}");
        output.WriteLine($"Application directory: {AppContext.BaseDirectory}");
        if (!OperatingSystem.IsLinux())
        {
            output.WriteLine("Platform: this diagnostic is for Linux.");
            return;
        }

        var platform = new LinuxPlatformService();
        string? steam = new SteamService(ReadSettings(AppPaths.ConfigRoot), platform).EffectivePath;
        output.WriteLine($"Steam root: {steam ?? "not found"}");
        bool steamRunning = OverlayAutoStart.IsSteamRunningForCurrentUser();
        output.WriteLine($"Steam running: {(steamRunning ? "yes" : "no")}");

        var sls = NativeSlsInstallation.Find();
        output.WriteLine($"SLSsteam launcher: {sls?.LauncherPath ?? "not detected"}");
        output.WriteLine($"SLSsteam module: {sls?.ModulePath ?? "not detected"}");
        output.WriteLine($"Active Steam integration: {ActiveSteamIntegration()}");
        int? browserPort;
        try { browserPort = StandaloneOverlay.FindCdpPortAsync(CancellationToken.None).GetAwaiter().GetResult(); }
        catch { browserPort = null; }
        output.WriteLine($"Steam browser debugging: {(browserPort is { } port ? $"reachable on port {port}" : "unavailable")}");
        output.WriteLine($"Steam browser marker: {(steam is not null && File.Exists(Path.Combine(steam, OverlaySetup.BrowserMarker)) ? "present" : "missing")}");
        bool hasWatcher = OverlayAutoStart.HasWatcher;
        bool enabled = OverlayAutoStart.IsEnabled(hasWatcher: hasWatcher);
        output.WriteLine($"Overlay autostart: {(!hasWatcher ? "not installed" : enabled ? "enabled" : "disabled")}");
        output.WriteLine($"Steam session watcher: {(OverlayAutoStart.IsWatchActive() ? "active" : "inactive")}");
        bool overlayRunning = OverlayAutoStart.IsRunning();
        output.WriteLine($"Overlay service: {(overlayRunning ? "running" : "not running")}");
        if (!overlayRunning && enabled && steamRunning)
            output.WriteLine("Overlay repair: luatools-linux --setup-overlay");
        if (!overlayRunning && !steamRunning)
            output.WriteLine("Overlay is idle while Steam is closed.");
        output.WriteLine($"Steam Lua directory: {(steam is not null && Directory.Exists(Path.Combine(steam, "config", "stplug-in")) ? "present" : "missing")}");
        output.WriteLine($"LuaTools config: {AppPaths.DataDir}");
        output.WriteLine($"SLSsteam config: {SlsConfigStatus()}");
        output.WriteLine("These checks do not verify download completion or game launch.");
    }

    internal static SettingsService ReadSettings(string root) => new(root, preserveCorrupt: false);

    internal static void PrintApp(TextWriter output, long appId)
    {
        if (!OperatingSystem.IsLinux())
        {
            output.WriteLine("Platform: this diagnostic is for Linux.");
            return;
        }

        output.WriteLine($"Steam App ID: {appId}");
        var steam = new SteamService(
            ReadSettings(AppPaths.ConfigRoot), new LinuxPlatformService());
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
        if (steam.StPlugInDir is { } luaDirectory)
        {
            string luaFile = Path.Combine(luaDirectory, appId + ".lua");
            LuaContents? lua = File.Exists(luaFile) ? LuaFileParser.Parse(luaFile, appId) : null;
            if (lua?.BaseAppId == appId && NativeSlsInstallation.Find() is not null)
            {
                try
                {
                    output.WriteLine("SLSsteam Library registration: " +
                        (SlsAppRegistration.IsRegistered(appId) ? "present" : "MISSING"));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                    InvalidDataException or YamlDotNet.Core.YamlException)
                { output.WriteLine("SLSsteam Library registration: config unreadable"); }
                output.WriteLine(SlsNativeDepotIntegration.Status(appId, lua));
            }
        }
        var clientHook = SteamSessionPreflight.Inspect();
        output.WriteLine($"Native Steam content hook: {clientHook}.");
        if (clientHook != SteamSessionPreflight.HookState.Loaded)
            output.WriteLine("Native Steam install: SLSsteam must be loaded into the content client " +
                "before an imported Lua can produce a depot plan.");
        try
        {
            var info = new SteamDepotInfo().GetAsync(appId).GetAwaiter().GetResult();
            if (info is not null)
            {
                string? platformHint = ContentPlatformHint(info);
                if (platformHint is not null) output.WriteLine(platformHint);
                var mainDepots = info.Depots.Where(d => !d.IsShared && !d.IsDlc);
                var expected = mainDepots.OrderByDescending(d => d.Size).FirstOrDefault();
                if (expected is { Size: > 0 })
                    output.WriteLine($"Largest declared content depot: {expected.Id}, " +
                        $"{expected.Size} bytes (metadata, not installed).");
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        { output.WriteLine("Steam depot metadata lookup unavailable."); }
        string? contentFailure = SteamContentHealth.Diagnose(steam.EffectivePath, appId);
        if (contentFailure is not null)
            output.WriteLine("Steam depot installation: " + contentFailure);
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

    internal static string? ContentPlatformHint(AppDepotInfo info)
    {
        var content = info.Depots.Where(d => !d.IsShared && !d.IsDlc).ToArray();
        bool windows = content.Any(d => d.Os?.Contains("windows", StringComparison.OrdinalIgnoreCase) == true);
        bool linux = content.Any(d => d.Os?.Contains("linux", StringComparison.OrdinalIgnoreCase) == true);
        if (windows && !linux && content.All(d => !string.IsNullOrWhiteSpace(d.Os)))
            return "Content platform: Windows-only depots. In Steam Properties > Compatibility, " +
                "verify Steam Play/Proton is enabled so Steam selects Windows depots. " +
                "This does not fix account-entitlement or missing hook errors.";
        return null;
    }

    private static string SlsConfigStatus()
    {
        string path = SlsConfig.ConfigPath;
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
        bool unreadable = false;
        bool flipperLoaded = false;
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    string maps = File.ReadAllText($"/proc/{process.Id}/maps");
                    if (SteamSessionPreflight.IsHookedContentClient(maps))
                        return "SLSsteam loaded in Steam content client";
                    flipperLoaded |= SteamSessionPreflight.HasMappedModule(maps, "SteamFlipper.so");
                }
                catch (IOException) { unreadable = true; }
                catch (UnauthorizedAccessException) { unreadable = true; }
            }
        }
        finally { foreach (var process in processes) process.Dispose(); }
        if (flipperLoaded) return "SteamFlipper loaded";
        if (processes.Length == 0) return "Steam is not running";
        return unreadable ? "could not inspect all Steam processes" :
            "SLSsteam not verified in Steam content client (launcher mapping alone is insufficient)";
    }
}
