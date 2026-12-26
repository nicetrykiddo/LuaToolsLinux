using LuaToolsGui.Services;
using Xunit;
using YamlDotNet.RepresentationModel;

namespace LuaToolsGui.Tests;

public sealed class SlsAdditionalAppsTests
{
    [Fact]
    public void AddsGameWithoutChangingOtherSettingsOrExistingEntries()
    {
        string dir = Directory.CreateTempSubdirectory("sls-additional-app-").FullName;
        try
        {
            string path = Path.Combine(dir, "config.yaml");
            const string original = "API: yes\nAdditionalApps:\n\n# keep the user's note\n  - 4922500\n  - 845640\nDlcData:\n";
            File.WriteAllText(path, original);
            Assert.True(SlsAdditionalApps.Ensure(960990, path));
            string updated = File.ReadAllText(path);
            Assert.Contains("AdditionalApps:\n  - 960990\n", updated);
            Assert.Contains("# keep the user's note\n  - 4922500\n  - 845640", updated);
            Assert.Equal(original, File.ReadAllText(path + ".luatools.bak"));
            SlsYamlValidation.Validate(updated);
            Assert.False(SlsAdditionalApps.Ensure(960990, path));
            Assert.Equal(updated, File.ReadAllText(path));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void AddsMissingSectionWithoutDamagingOtherSettings()
    {
        string dir = Directory.CreateTempSubdirectory("sls-additional-app-").FullName;
        try
        {
            string path = Path.Combine(dir, "config.yaml");
            File.WriteAllText(path, "API: yes\nSafeMode: no\n");
            Assert.True(SlsAdditionalApps.Ensure(532210, path));
            string updated = File.ReadAllText(path);
            Assert.Contains("SafeMode: no\nAdditionalApps:\n  - 532210\n", updated);
            SlsYamlValidation.Validate(updated);
            Assert.False(SlsAdditionalApps.Ensure(532210, path));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void RefusesBrokenYamlWithoutModifyingAnything()
    {
        string dir = Directory.CreateTempSubdirectory("sls-additional-app-").FullName;
        try
        {
            string path = Path.Combine(dir, "config.yaml");
            const string original = "API: yes\nSafeMode: [broken\n";
            File.WriteAllText(path, original);
            Assert.Throws<InvalidDataException>(() => SlsAdditionalApps.Ensure(960990, path));
            Assert.Equal(original, File.ReadAllText(path));
            Assert.False(File.Exists(path + ".luatools.bak"));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void RefusesInvalidSteamAppId()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SlsAdditionalApps.Ensure(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => SlsAdditionalApps.Ensure(uint.MaxValue + 1L));
    }
}
