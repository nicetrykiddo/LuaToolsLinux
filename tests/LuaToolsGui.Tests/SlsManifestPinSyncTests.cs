using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SlsManifestPinSyncTests
{
    [Fact]
    public void ReadsOnlyActivePins()
    {
        var pins = SlsManifestPinSync.ReadPins("""
            addappid(2406770)
            -- setManifestid(2406771, "111")
            setManifestid(2406771, "222", 1)
            setManifestid(2406772, "333")
            """);
        Assert.Equal((ulong)222, pins[2406771]);
        Assert.Equal((ulong)333, pins[2406772]);
        Assert.Equal(2, pins.Count);
    }

    [Fact]
    public void ReplacesOnlyOneAppAndLeavesOtherPinsAndSettingsUnchanged()
    {
        string folder = Directory.CreateTempSubdirectory("sls-pins-").FullName;
        string file = Path.Combine(folder, "config.yaml");
        try
        {
            File.WriteAllText(file, "Notifications: yes\nManifestPins:\n  123:\n    locked: true\n    depots:\n      456: \"789\"\nAutoUpdateApps: yes\n");
            SlsManifestPinSync.UpdateConfig(file, 2406770,
                new Dictionary<long, ulong> { [2406771] = 111 });
            string updated = File.ReadAllText(file);
            Assert.Contains("  123:\n", updated);
            Assert.Contains("  2406770:\n    locked: true\n    depots:\n      2406771: \"111\"", updated);
            Assert.Contains("AutoUpdateApps: yes", updated);
            SlsManifestPinSync.UpdateConfig(file, 2406770, new Dictionary<long, ulong>());
            string removed = File.ReadAllText(file);
            Assert.DoesNotContain("  2406770:", removed);
            Assert.Contains("  123:", removed);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void UnpinnedGameDoesNotCreateManifestPins()
    {
        string folder = Directory.CreateTempSubdirectory("sls-pins-").FullName;
        string file = Path.Combine(folder, "config.yaml");
        try
        {
            File.WriteAllText(file, "Notifications: yes\nAutoUpdateApps: yes\n");
            SlsManifestPinSync.UpdateConfig(file, 2406770, new Dictionary<long, ulong>());
            Assert.Equal("Notifications: yes\nAutoUpdateApps: yes\n", File.ReadAllText(file));
            SlsManifestPinSync.UpdateConfig(file, 2406770, new Dictionary<long, ulong> { [2406771] = 777 });
            Assert.Contains("ManifestPins:", File.ReadAllText(file));
            Assert.Contains("      2406771: \"777\"", File.ReadAllText(file));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task SimultaneousGamePinUpdatesDoNotEraseEachOther()
    {
        string folder = Directory.CreateTempSubdirectory("sls-pin-race-").FullName;
        string file = Path.Combine(folder, "config.yaml");
        try
        {
            File.WriteAllText(file, "Notifications: yes\nManifestPins:\nAutoUpdateApps: yes\n");
            await Task.WhenAll(Enumerable.Range(1, 12).Select(i => Task.Run(() =>
                SlsManifestPinSync.UpdateConfig(file, 2406700 + i,
                    new Dictionary<long, ulong> { [2406800 + i] = (ulong)(100 + i) }))));
            string text = File.ReadAllText(file);
            for (int i = 1; i <= 12; i++)
            {
                Assert.Contains($"  {2406700 + i}:\n", text);
                Assert.Contains($"      {2406800 + i}: \"{100 + i}\"", text);
            }
            Assert.Contains("AutoUpdateApps: yes", text);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void InvalidAppIdCannotMutateConfig()
    {
        string folder = Directory.CreateTempSubdirectory("sls-pins-").FullName;
        string file = Path.Combine(folder, "config.yaml");
        try
        {
            File.WriteAllText(file, "ManifestPins:\n");
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                SlsManifestPinSync.UpdateConfig(file, -1, new Dictionary<long, ulong> { [10] = 99 }));
            Assert.Equal("ManifestPins:\n", File.ReadAllText(file));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
