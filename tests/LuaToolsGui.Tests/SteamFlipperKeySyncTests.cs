using System.Text;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SteamFlipperKeySyncTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "sf-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void SyncPreservesConfigAndRefusesRunningSteam()
    {
        string steam = Path.Combine(_root, "Steam");
        string scripts = Path.Combine(steam, "config", "stplug-in");
        Directory.CreateDirectory(scripts);
        File.WriteAllText(Path.Combine(steam, "steam.sh"), "");
        string config = Path.Combine(steam, "config", "config.vdf");
        string oldKey = new('a', 64);
        string newKey = new('b', 64);
        string ignoredKey = new('c', 64);
        string body = "\"InstallConfigStore\"\n{\n\"depots\"\n{\n\"222\"\n{\n\"DecryptionKey\" \"" +
            oldKey + "\"\n}\n}\n\"account\" \"caf\u00e9\u00ff\"\n}";
        byte[] original = Encoding.Latin1.GetBytes(body);
        File.WriteAllBytes(config, original);
        File.WriteAllText(Path.Combine(scripts, "123.lua"),
            "addappid(222, 1, \"" + oldKey + "\")\n" +
            "addappid(321, 1, \"" + newKey + "\")\n" +
            "-- addappid(444, 1, \"" + ignoredKey + "\")");

        var preview = SteamFlipperKeySync.Sync(steam, preview: true, steamRunning: () => false);
        Assert.True(preview.Success);
        Assert.Equal(1, preview.Added);
        Assert.Equal(1, preview.AlreadyPresent);
        Assert.Equal(original, File.ReadAllBytes(config));

        var blocked = SteamFlipperKeySync.Sync(steam, preview: false, steamRunning: () => true);
        Assert.False(blocked.Success);
        Assert.Equal(original, File.ReadAllBytes(config));

        var synced = SteamFlipperKeySync.Sync(steam, preview: false, steamRunning: () => false);
        Assert.True(synced.Success);
        Assert.Equal(1, synced.Added);
        Assert.NotNull(synced.Backup);
        Assert.Equal(original, File.ReadAllBytes(synced.Backup!));
        string updated = Encoding.Latin1.GetString(File.ReadAllBytes(config));
        Assert.Contains("caf\u00e9\u00ff", updated);
        Assert.Contains(newKey, updated);
        Assert.DoesNotContain(ignoredKey, updated);

        var again = SteamFlipperKeySync.Sync(steam, preview: false, steamRunning: () => false);
        Assert.True(again.Success);
        Assert.Equal(0, again.Added);
        Assert.Equal(2, again.AlreadyPresent);
    }

    [Fact]
    public void SyncCreatesMissingDepotsBlockInsideInstallConfigStore()
    {
        string steam = Path.Combine(_root, "Steam");
        string scripts = Path.Combine(steam, "config", "stplug-in");
        Directory.CreateDirectory(scripts);
        File.WriteAllText(Path.Combine(steam, "steam.sh"), "");
        string config = Path.Combine(steam, "config", "config.vdf");
        string original = "\"InstallConfigStore\"\n{\n\"Software\" { \"Valve\" { \"Steam\" {} } }\n}\n";
        File.WriteAllText(config, original);
        File.WriteAllText(Path.Combine(scripts, "123.lua"),
            "addappid(321, 1, \"" + new string('b', 64) + "\")");

        var result = SteamFlipperKeySync.Sync(steam, preview: false, steamRunning: () => false);
        Assert.True(result.Success, result.Error);
        Assert.Equal(1, result.Added);
        Assert.Equal(original, File.ReadAllText(result.Backup!));
        var tree = Vdf.Parse(File.ReadAllText(config));
        Assert.Equal(new string('b', 64), tree.Get("InstallConfigStore")?.Get("depots")?
            .Get("321")?.Text("DecryptionKey"));
        Assert.True(SteamFlipperKeySync.Sync(steam, preview: false, steamRunning: () => false).Success);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
