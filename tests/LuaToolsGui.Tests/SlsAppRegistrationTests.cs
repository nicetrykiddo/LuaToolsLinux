using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SlsAppRegistrationTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("luatools-sls-apps-").FullName;
    private string Config => Path.Combine(_dir, "config.yaml");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void ImportAndRemoveManageOnlyMarkedAppWithoutDeletingManualEntries()
    {
        const string original = "API: yes\nAdditionalApps:\n  - 200900\n  # a user comment\nManifestIds:\n  105601: '123456'\n";
        File.WriteAllText(Config, original);
        Assert.True(SlsAppRegistration.Register(960990, Config));
        Assert.True(SlsAppRegistration.IsRegistered(960990, Config));
        Assert.False(SlsAppRegistration.Register(960990, Config));
        string updated = File.ReadAllText(Config);
        Assert.Contains("  - 960990 # LuaToolsLinux-managed", updated);
        Assert.Contains("  - 200900", updated);
        Assert.Contains("  # a user comment", updated);
        Assert.True(SlsAppRegistration.UnregisterManaged(960990, Config));
        Assert.False(SlsAppRegistration.IsRegistered(960990, Config));
        Assert.False(SlsAppRegistration.UnregisterManaged(960990, Config));
        Assert.Equal(original, File.ReadAllText(Config));
        Assert.Equal(original, File.ReadAllText(Config + ".luatools.bak"));
    }

    [Fact]
    public void ExistingManualRegistrationIsNeverClaimedOrDeleted()
    {
        const string original = "AdditionalApps:\n  - 960990\n  - 532210\nAPI: yes\n";
        File.WriteAllText(Config, original);
        Assert.False(SlsAppRegistration.Register(960990, Config));
        Assert.True(SlsAppRegistration.IsRegistered(960990, Config));
        Assert.False(SlsAppRegistration.UnregisterManaged(960990, Config));
        Assert.Equal(original, File.ReadAllText(Config));
    }

    [Theory]
    [InlineData("API: yes\nAdditionalApps: []\n", "AdditionalApps:\n  - 960990 # LuaToolsLinux-managed")]
    [InlineData("API: yes\n", "AdditionalApps:\n  - 960990 # LuaToolsLinux-managed")]
    [InlineData("API: yes\nAdditionalApps:\n", "AdditionalApps:\n  - 960990 # LuaToolsLinux-managed")]
    public void SupportsEmptyOrMissingAdditionalAppsSection(string original, string expected)
    {
        File.WriteAllText(Config, original);
        Assert.True(SlsAppRegistration.Register(960990, Config));
        SlsYamlValidation.Validate(File.ReadAllText(Config));
        Assert.Contains(expected, File.ReadAllText(Config));
        Assert.True(SlsAppRegistration.UnregisterManaged(960990, Config));
        Assert.False(SlsAppRegistration.IsRegistered(960990, Config));
    }

    [Theory]
    [InlineData("AdditionalApps:\n  - 960990\nAdditionalApps:\n  - 532210\n")]
    [InlineData("AdditionalApps: 960990\n")]
    public void RefusesUnsafeConfigurationAndPreservesOriginal(string original)
    {
        File.WriteAllText(Config, original);
        Assert.Throws<InvalidDataException>(() => SlsAppRegistration.Register(960990, Config));
        Assert.Equal(original, File.ReadAllText(Config));
        Assert.False(File.Exists(Config + ".luatools.bak"));
    }

    [Fact]
    public void OtherAppAndUnknownExternalRegistrationRemainUntouched()
    {
        File.WriteAllText(Config, "AdditionalApps:\n  - 532210\n");
        Assert.True(SlsAppRegistration.Register(960990, Config));
        Assert.False(SlsAppRegistration.UnregisterManaged(532210, Config));
        Assert.True(SlsAppRegistration.IsRegistered(532210, Config));
        Assert.True(SlsAppRegistration.UnregisterManaged(960990, Config));
        Assert.True(SlsAppRegistration.IsRegistered(532210, Config));
    }
}
