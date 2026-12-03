using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SettingsServiceTests
{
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
}
