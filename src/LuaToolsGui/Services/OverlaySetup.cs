using LuaToolsGui.Platform;

namespace LuaToolsGui.Services;

/// <summary>
/// First-run setup for Steam's built-in Store-page LuaTools panel.
/// This creates the CEF marker and activates the Steam-session watcher.
/// It never launches the Avalonia desktop window or restarts Steam.
/// </summary>
internal static class OverlaySetup
{
    internal const string BrowserMarker = ".cef-enable-remote-debugging";

    internal static int Run(TextWriter output)
    {
        if (!OperatingSystem.IsLinux())
        {
            output.WriteLine("Steam overlay setup is supported on Linux.");
            return 1;
        }

        var platform = new LinuxPlatformService();
        var steam = new SteamService(new SettingsService(), platform);
        try
        {
            bool created = EnsureBrowserMarker(steam);
            bool hasWatcher = OverlayAutoStart.HasWatcher;
            if (hasWatcher)
                OverlayAutoStart.SetEnabled(true);

            if (OverlayAutoStart.IsDisabled())
            {
                output.WriteLine("Overlay is disabled. Run the portable installer or install the Arch package, then enable overlay startup.");
                return 1;
            }

            bool watching = hasWatcher && OverlayAutoStart.ActivateWatch(restart: true);
            bool manual = !hasWatcher || (!watching && PortableReleaseUpdate.IsPortableInstall(Environment.ProcessPath));
            bool ready = watching || (manual && (!OverlayAutoStart.IsSteamRunningForCurrentUser() ||
                OverlayAutoStart.Restart(Environment.ProcessPath)));
            if (!ready)
            {
                output.WriteLine("Steam is configured, but overlay startup could not be activated.");
                return 1;
            }

            output.WriteLine(created
                ? "Enabled Steam Store browser integration."
                : "Steam Store browser integration is already configured.");
            if (StandaloneOverlay.FindCdpPortAsync(CancellationToken.None).GetAwaiter().GetResult() is not null)
                output.WriteLine("Open a Steam game Store page and use the inline LuaTools controls above the purchase area.");
            else if (platform.IsSteamRunning())
            {
                output.WriteLine("Steam is running without an accessible browser debugging endpoint.");
                output.WriteLine("Fully exit Steam and relaunch through your configured Steam wrapper with -cef-enable-debugging.");
                output.WriteLine("Then run 'luatools-linux --doctor' and confirm browser debugging is reachable.");
            }
            else
                output.WriteLine("Start Steam, then open a game Store page for the inline LuaTools controls.");

            if (!watching)
                output.WriteLine("Automatic startup is unavailable. Run luatools-linux --setup-overlay while Steam is open for a manual session.");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            output.WriteLine("Steam overlay setup failed: " + ex.Message);
            return 1;
        }
    }

    /// <summary>
    /// Add Steam's CEF opt-in file, without changing an existing file or launcher.
    /// Returns true only when the marker was created by this call.
    /// </summary>
    internal static bool EnsureBrowserMarker(SteamService steam)
    {
        if (!steam.IsValid || steam.EffectivePath is not { } root)
            throw new DirectoryNotFoundException("Native Steam was not found. Check the Steam path in Settings.");

        string marker = Path.Combine(root, BrowserMarker);
        if (File.Exists(marker)) return false;
        if (Directory.Exists(marker))
            throw new IOException("The Steam browser marker path is occupied by a directory.");
        try
        {
            using var file = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            return true;
        }
        catch (IOException) when (File.Exists(marker)) { return false; }
    }
}
