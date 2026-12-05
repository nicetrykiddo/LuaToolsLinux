using LuaToolsGui.Platform;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class OverlaySetupTests
{
    [Fact]
    public void BrowserMarkerSetupIsIdempotentAndPreservesExistingMarker()
    {
        string root = Directory.CreateTempSubdirectory("luatools-overlay-setup-").FullName;
        try
        {
            string steamRoot = Path.Combine(root, "steam");
            Directory.CreateDirectory(steamRoot);
            File.WriteAllText(Path.Combine(steamRoot, "steam.sh"), "#!/bin/sh\n");
            var settings = new SettingsService(root) { SteamPathOverride = steamRoot };
            var steam = new SteamService(settings, new LinuxPlatformService());

            Assert.True(OverlaySetup.EnsureBrowserMarker(steam));
            string marker = Path.Combine(steamRoot, OverlaySetup.BrowserMarker);
            Assert.True(File.Exists(marker));

            File.WriteAllText(marker, "user-managed");
            Assert.False(OverlaySetup.EnsureBrowserMarker(steam));
            Assert.Equal("user-managed", File.ReadAllText(marker));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void MissingSteamLauncherCannotCreateMarker()
    {
        string root = Directory.CreateTempSubdirectory("luatools-overlay-setup-").FullName;
        try
        {
            var settings = new SettingsService(root) { SteamPathOverride = root };
            var steam = new SteamService(settings, new LinuxPlatformService());
            Assert.Throws<DirectoryNotFoundException>(() => OverlaySetup.EnsureBrowserMarker(steam));
            Assert.False(File.Exists(Path.Combine(root, OverlaySetup.BrowserMarker)));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void DoesNotOverwriteDirectoryAtBrowserMarkerPath()
    {
        string root = Directory.CreateTempSubdirectory("luatools-overlay-setup-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "steam.sh"), "#!/bin/sh\n");
            string marker = Path.Combine(root, OverlaySetup.BrowserMarker);
            Directory.CreateDirectory(marker);
            var settings = new SettingsService(root) { SteamPathOverride = root };
            var steam = new SteamService(settings, new LinuxPlatformService());
            Assert.Throws<IOException>(() => OverlaySetup.EnsureBrowserMarker(steam));
            Assert.True(Directory.Exists(marker));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
