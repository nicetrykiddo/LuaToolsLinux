using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class OverlayAutoStartTests
{
    [Fact]
    public void MissingBrowserMarkerRepairsOnlyWhenOverlayEnabled()
    {
        if (!OperatingSystem.IsLinux()) return;
        string root = Directory.CreateTempSubdirectory("luatools-autorepair-").FullName;
        try
        {
            string steamRoot = Path.Combine(root, "Steam");
            Directory.CreateDirectory(steamRoot);
            File.WriteAllText(Path.Combine(steamRoot, "steam.sh"), "#!/bin/sh\n");
            var settings = new SettingsService(root) { SteamPathOverride = steamRoot };
            var steam = new SteamService(settings, new LuaToolsGui.Platform.LinuxPlatformService());
            string marker = Path.Combine(steamRoot, OverlaySetup.BrowserMarker);

            Assert.True(OverlayAutoStart.RepairBrowserMarker(steam, root, hasWatcher: true));
            Assert.True(File.Exists(marker));
            Assert.False(OverlayAutoStart.RepairBrowserMarker(steam, root, hasWatcher: true));
            File.Delete(marker);
            OverlayAutoStart.SetEnabled(false, root, hasWatcher: true);
            Assert.False(OverlayAutoStart.RepairBrowserMarker(steam, root, hasWatcher: true));
            Assert.False(File.Exists(marker));
            OverlayAutoStart.SetEnabled(true, root, hasWatcher: true);
            Assert.True(OverlayAutoStart.RepairBrowserMarker(steam, root, hasWatcher: true));
            Assert.True(File.Exists(marker));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void PerUserSwitchOverridesPackagedDesktopStartup()
    {
        string root = Path.Combine(Path.GetTempPath(), "luatools-startup-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.True(OverlayAutoStart.IsEnabled(root, hasWatcher: true));

            OverlayAutoStart.SetEnabled(false, root, hasWatcher: true);
            Assert.True(OverlayAutoStart.IsDisabled(root));
            Assert.False(OverlayAutoStart.IsEnabled(root, hasWatcher: true));

            OverlayAutoStart.SetEnabled(true, root, hasWatcher: true);
            Assert.False(OverlayAutoStart.IsDisabled(root));
            Assert.True(OverlayAutoStart.IsEnabled(root, hasWatcher: true));
            Assert.False(File.Exists(Path.Combine(root, "autostart", "luatools-overlay.desktop")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void SetupPreservesUserLauncherAndUnrelatedSettings()
    {
        string root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string path = Path.Combine(root, "autostart", "luatools-overlay.desktop");
            const string original = "[Desktop Entry]\nExec=/custom/start\nName=Custom\nHidden=false\n";
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, original);
            OverlayAutoStart.SetEnabled(true, root, hasWatcher: true);
            Assert.Equal(original, File.ReadAllText(path));
            OverlayAutoStart.SetEnabled(false, root, hasWatcher: true);
            Assert.True(OverlayAutoStart.IsDisabled(root));
            OverlayAutoStart.SetEnabled(true, root, hasWatcher: true);
            Assert.False(OverlayAutoStart.IsDisabled(root));
            Assert.Contains("Exec=/custom/start", File.ReadAllLines(path));
            Assert.Contains("Name=Custom", File.ReadAllLines(path));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void OverlayRestartSelectorOnlyRecognizesOurHeadlessProcess()
    {
        Assert.True(OverlayAutoStart.IsOverlayCommandLine(
            ["/usr/lib/luatools-linux/LuaTools", "--overlay-service"]));
        Assert.True(OverlayAutoStart.IsOverlayCommandLine(
            ["dotnet", "/tmp/LuaTools.dll", "--overlay-service"]));
        Assert.True(OverlayAutoStart.IsOverlayCommandLine(
            ["/usr/bin/luatools-linux", "--overlay-service"]));
        Assert.False(OverlayAutoStart.IsOverlayCommandLine(
            ["/home/user/.local/share/Steam/ubuntu12_32/steam", "--overlay-service"]));
        Assert.False(OverlayAutoStart.IsOverlayCommandLine(
            ["/usr/lib/luatools-linux/LuaTools", "--doctor"]));
        Assert.False(OverlayAutoStart.IsOverlayCommandLine(
            ["bash", "-c", "luatools-linux --overlay-service"]));
        Assert.False(OverlayAutoStart.IsOverlayCommandLine(
            ["/usr/lib/luatools-linux/LuaTools", "--smoke-test"]));
    }

    [Fact]
    public void CannotEnableAbsentPackageEntry()
    {
        string root = Path.Combine(Path.GetTempPath(), "luatools-startup-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Throws<FileNotFoundException>(() => OverlayAutoStart.SetEnabled(true, root, hasWatcher: false));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void PortableWatcherUsesTheUserUnitsAndDoesNotBorrowArchFiles()
    {
        if (!OperatingSystem.IsLinux()) return;
        string home = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string config = Path.Combine(home, "my config");
            string portable = Path.Combine(home, "my data", "luatools-linux");
            string exe = Path.Combine(portable, "LuaTools");
            string launcher = Path.Combine(home, ".local", "bin", "luatools-linux");
            string entry = Path.Combine(home, "etc", "luatools-overlay.desktop");
            string system = Path.Combine(home, "system");
            string user = Path.Combine(config, "systemd", "user");
            bool Installed(string path) => OverlayAutoStart.WatcherInstalled(config, path, portable, home, entry, system);
            static void Create(string path)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "");
            }

            Create(entry);
            Create(Path.Combine(system, "luatools-steam-session.service"));
            Assert.False(Installed("/usr/lib/luatools-linux/LuaTools"));
            Create(Path.Combine(system, "luatools-steam-session.path"));
            Assert.True(Installed("/usr/lib/luatools-linux/LuaTools"));
            Create(exe);
            Create(launcher);
            Create(Path.Combine(portable, "install-portable.sh"));
            Create(Path.Combine(user, "luatools-steam-session.path"));
            Assert.False(Installed(exe));
            File.Delete(entry);
            Create(Path.Combine(user, "luatools-steam-session.service"));
            Assert.True(Installed(exe));
            OverlayAutoStart.SetEnabled(false, config, Installed(exe));
            Assert.False(OverlayAutoStart.IsEnabled(config, Installed(exe)));
            OverlayAutoStart.SetEnabled(true, config, Installed(exe));
            Assert.True(OverlayAutoStart.IsEnabled(config, Installed(exe)));
            File.Delete(launcher);
            Assert.False(Installed(exe));
        }
        finally { Directory.Delete(home, recursive: true); }
    }
}
