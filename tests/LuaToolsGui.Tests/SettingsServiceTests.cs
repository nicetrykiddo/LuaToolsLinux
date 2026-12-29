using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SettingsServiceTests
{
    [Fact]
    public void DoctorReadsTheBackupWithoutRenamingOrReplacingDamagedPreferences()
    {
        string root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var settings = new SettingsService(root) { SteamPathOverride = "/fixture" };
            settings.FastFetch = true;
            string file = Path.Combine(root, "LuaToolsGui", "settings.json");
            File.WriteAllText(file, "partial");
            File.WriteAllText(file + ".corrupt", "previous");
            Assert.Equal("/fixture", LinuxDoctor.ReadSettings(root).SteamPathOverride);
            Assert.Equal("partial", File.ReadAllText(file));
            Assert.Equal("previous", File.ReadAllText(file + ".corrupt"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void OverlayAndDesktopWritesKeepEachOthersSettings()
    {
        string root = Directory.CreateTempSubdirectory("luatools-settings-").FullName;
        try
        {
            var desktop = new SettingsService(root);
            var overlay = new SettingsService(root);
            desktop.HubcapApiKey = "test-value";
            Assert.True(StandaloneOverlay.SaveOverlaySetting(overlay, "auto-update", "false"));
            Assert.False(StandaloneOverlay.SaveOverlaySetting(overlay, "dns", "bad-value"));
            desktop.FastFetch = true;
            overlay.Reload();

            Assert.Equal("test-value", overlay.HubcapApiKey);
            Assert.False(overlay.AutoUpdateApps);
            Assert.True(overlay.FastFetch);
            Assert.Equal("Auto", overlay.DnsMode);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ReleaseChannelIsPersistentAndValidatesValues()
    {
        string root = Directory.CreateTempSubdirectory("luatools-release-").FullName;
        try
        {
            var prefs = new SettingsService(root);
            Assert.Equal("Stable", prefs.UpdateChannel);
            prefs.UpdateChannel = "Beta";
            Assert.Equal("Beta", new SettingsService(root).UpdateChannel);
            prefs.UpdateChannel = "whatever";
            Assert.Equal("Stable", new SettingsService(root).UpdateChannel);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void AutomaticApplicationUpdateOptOutPersistsIndependentlyOfGameUpdates()
    {
        string root = Directory.CreateTempSubdirectory("luatools-updates-").FullName;
        try
        {
            var settings = new SettingsService(root);
            Assert.True(settings.AutomaticApplicationUpdates);
            settings.AutomaticApplicationUpdates = false;
            var reloaded = new SettingsService(root);
            Assert.False(reloaded.AutomaticApplicationUpdates);
            Assert.True(reloaded.AutoUpdateApps);
            reloaded.AutomaticApplicationUpdates = true;
            Assert.True(new SettingsService(root).AutomaticApplicationUpdates);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void DnsModeSurvivesAsOnlySavedPreference()
    {
        string root = Path.Combine(Path.GetTempPath(), "luatools-settings-" + Guid.NewGuid().ToString("N"));
        try
        {
            var settings = new SettingsService(root);
            settings.DnsMode = "Never";

            Assert.True(File.Exists(Path.Combine(root, "LuaToolsGui", "settings.json")));
            Assert.Equal("Never", new SettingsService(root).DnsMode);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
    [Fact]
    public void HubcapApiKeyAndBackupsAreOwnerOnly()
    {
        if (!OperatingSystem.IsLinux()) return;
        string root = Directory.CreateTempSubdirectory("luatools-secret-pref-").FullName;
        try
        {
            var settings = new SettingsService(root);
            settings.HubcapApiKey = "smm_test_secret";
            settings.FastFetch = true;
            string path = Path.Combine(root, "LuaToolsGui", "settings.json");
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(path));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(path + ".bak"));
            Assert.DoesNotContain(Directory.EnumerateFiles(Path.GetDirectoryName(path)!),
                file => file.EndsWith(".tmp", StringComparison.Ordinal));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ExistingWorldReadableApiKeyFileIsRepairedAtStartup()
    {
        if (!OperatingSystem.IsLinux()) return;
        string root = Directory.CreateTempSubdirectory("luatools-settings-migrate-").FullName;
        try
        {
            string directory = Path.Combine(root, "LuaToolsGui");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "settings.json");
            File.WriteAllText(path, "{\"HubcapApiKey\":\"smm_legacy_token\"}");
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite |
                UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            File.Copy(path, path + ".bak");
            File.SetUnixFileMode(path + ".bak", UnixFileMode.UserRead |
                UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            var settings = new SettingsService(root);
            Assert.Equal("smm_legacy_token", settings.HubcapApiKey);
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(path));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(path + ".bak"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

}
