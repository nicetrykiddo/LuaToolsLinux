using LuaToolsGui.Platform;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SlsConfigurationTests
{
    [Fact]
    public void RepairCommandPreservesOriginalAndIsIdempotent()
    {
        string folder = Directory.CreateTempSubdirectory("luatools-sls-repair-").FullName;
        try
        {
            string path = Path.Combine(folder, "config.yaml");
            const string before = "API: yes\nAdditionalApps:\n- 200900\n\n  - 1888660\n";
            File.WriteAllText(path, before);
            Assert.True(SlsYamlValidation.RepairFile(path));
            Assert.Equal(before, File.ReadAllText(path + ".luatools.bak"));
            string after = File.ReadAllText(path);
            SlsYamlValidation.Validate(after);
            Assert.Contains("AdditionalApps:\n  - 200900", after);
            Assert.False(SlsYamlValidation.RepairFile(path));
            Assert.Equal(after, File.ReadAllText(path));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void RepairCommandRejectsUnrelatedSyntaxErrorsWithoutModification()
    {
        string folder = Directory.CreateTempSubdirectory("luatools-sls-invalid-").FullName;
        try
        {
            string path = Path.Combine(folder, "config.yaml");
            const string before = "DisableFamilyShareLock: no\n  - 200900\n";
            File.WriteAllText(path, before);
            Assert.Throws<InvalidDataException>(() => SlsYamlValidation.RepairFile(path));
            Assert.Equal(before, File.ReadAllText(path));
            Assert.False(File.Exists(path + ".luatools.bak"));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void RepairsUnindentedAppListWithoutChangingOtherSettings()
    {
        const string malformed =
            "API: yes\nAdditionalApps:\n- 200900\n- 1888660\n\n  - 105600\nDlcData:\n  42:\n    43: \"Sample\"\n";
        string repaired = SlsYamlValidation.NormalizeKnownListIndentation(malformed);
        Assert.Contains("AdditionalApps:\n  - 200900\n  - 1888660", repaired);
        Assert.Contains("  - 105600\nDlcData:", repaired);
        Assert.Contains("    43: \"Sample\"", repaired);
        SlsYamlValidation.Validate(repaired);
        Assert.Equal(repaired, SlsYamlValidation.NormalizeKnownListIndentation(repaired));
    }

    [Fact]
    public void DoesNotRepairListItemsUnderScalarSettings()
    {
        const string malformed = "DisableFamilyShareLock: no\n  - 200900\n";
        Assert.Equal(malformed, SlsYamlValidation.NormalizeKnownListIndentation(malformed));
        Assert.Throws<InvalidDataException>(() => SlsYamlValidation.Validate(malformed));
    }
}
