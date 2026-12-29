using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SlsNativeDepotIntegrationTests
{
    private const string Key = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static LuaContents Game(bool pin = true) => new(960990,
        [
            new LuaEntry(960990, null, null, null, null),
            new LuaEntry(960991, Key, null, null, null),
        ],
        pin ? new Dictionary<long, string> { [960991] = "1913757105463724521" } : new Dictionary<long, string>(),
        new Dictionary<long, string> { [960992] = "999" },
        [new LuaEntry(960992, new string('b', 64), null, null, null)])
        { AppTokens = new Dictionary<long, ulong> { [960990] = 123456789 } };

    [Fact]
    public void NativeDownloadImportPublishesOnlyActiveDepotsAndKeepsOtherGames()
    {
        const string initial = "API: yes\nAdditionalApps:\n  - 105600\nAdditionalDepots:\n  - 105601\nDecryptionKeys:\n  105601: \"0000000000000000000000000000000000000000000000000000000000000000\"\nDisableUpdates: yes\n";
        string next = Assert.IsType<string>(
            SlsNativeDepotIntegration.UpdateText(960990, Game(), initial));
        Assert.Contains("  - 960991 # LuaToolsLinux:960990", next);
        Assert.Contains("  960991: \"" + Key + "\" # LuaToolsLinux:960990", next);
        Assert.Contains("  960991: 1913757105463724521 # LuaToolsLinux:960990", next);
        Assert.Contains("  960990: 123456789 # LuaToolsLinux:960990", next);
        Assert.Contains("DisableUpdates: no", next);
        Assert.Contains("  - 105601", next);
        Assert.DoesNotContain("  - 960992", next);
        Assert.DoesNotContain(new string('b', 64), next);
        Assert.Null(SlsNativeDepotIntegration.UpdateText(960990, Game(), next));
        string removed = Assert.IsType<string>(
            SlsNativeDepotIntegration.UpdateText(960990, null, next));
        Assert.DoesNotContain("LuaToolsLinux:960990", removed);
        Assert.Contains("  - 105601", removed);
        Assert.Contains("  105601:", removed);
        Assert.Contains("DisableUpdates: no", removed); // global option isn't restored on per-app removal
        Assert.Null(SlsNativeDepotIntegration.UpdateText(960990, null, removed));
    }

    [Fact]
    public void UnpinnedImportDoesNotPublishCommentedBuilds()
    {
        const string initial = "API: yes\nDisableUpdates: no\n";
        string synced = Assert.IsType<string>(
            SlsNativeDepotIntegration.UpdateText(960990, Game(pin: false), initial));
        Assert.DoesNotContain("1913757105463724521", synced);
        Assert.DoesNotContain("  960992:", synced);
        Assert.Contains("  960991: \"" + Key + "\"", synced);
    }

    [Fact]
    public void ExternalDepotKeyIsPreservedAndNeverOverwritten()
    {
        const string initial = "API: yes\nDecryptionKeys:\n  960991: \"different\"\nDisableUpdates: no\n";
        string updated = Assert.IsType<string>(
            SlsNativeDepotIntegration.UpdateText(960990, Game(), initial));
        Assert.Contains("  960991: \"different\"", updated);
        Assert.DoesNotContain("  960991: \"" + Key + "\"", updated);
    }

    [Fact]
    public void RejectsInvalidKeysAndDoesNotWriteAnySecrets()
    {
        var invalid = Game() with
        {
            Entries = [new LuaEntry(960990, null, null, null, null),
                       new LuaEntry(960991, "not-a-key", null, null, null)]
        };
        Assert.Throws<InvalidDataException>(() =>
            SlsNativeDepotIntegration.UpdateText(960990, invalid, "API: yes\n"));
    }

    [Fact]
    public void ChangingBuildReplacesOnlyAppOwnedManifestPin()
    {
        const string initial = "API: yes\nManifestIds:\n  105601: 98765\nDisableUpdates: no\n";
        string first = Assert.IsType<string>(
            SlsNativeDepotIntegration.UpdateText(960990, Game(), initial));
        string second = Assert.IsType<string>(SlsNativeDepotIntegration.UpdateText(
            960990, Game() with { ActivePins = new Dictionary<long, string> { [960991] = "987654321" } }, first));
        Assert.DoesNotContain("1913757105463724521", second);
        Assert.Contains("960991: 987654321 # LuaToolsLinux:960990", second);
        Assert.Contains("105601: 98765", second);
    }
    [Fact]
    public void ManagedAppAndNativeDepotsCommitAndCleanupTogether()
    {
        string root = Directory.CreateTempSubdirectory("luatools-sls-atomic-").FullName;
        try
        {
            string config = Path.Combine(root, "config.yaml");
            const string original = "API: yes\nAdditionalApps:\n  - 532210\n" +
                "AdditionalDepots:\n  - 532211\nDisableUpdates: no\n";
            File.WriteAllText(config, original);

            Assert.True(SlsNativeDepotIntegration.SyncManagedApp(960990, Game(), config));
            string after = File.ReadAllText(config);
            Assert.Contains("  - 960990 # LuaToolsLinux-managed", after);
            Assert.Contains("  - 960991 # LuaToolsLinux:960990", after);
            Assert.Contains("  960991: \\"" + Key + "\\" # LuaToolsLinux:960990", after);
            Assert.True(SlsAppRegistration.IsRegistered(960990, config));
            Assert.False(SlsNativeDepotIntegration.SyncManagedApp(960990, Game(), config));

            Assert.True(SlsNativeDepotIntegration.RemoveManagedApp(960990, config));
            Assert.False(SlsAppRegistration.IsRegistered(960990, config));
            string cleaned = File.ReadAllText(config);
            Assert.DoesNotContain("LuaToolsLinux", cleaned);
            Assert.Contains("  - 532210", cleaned);
            Assert.Contains("  - 532211", cleaned);
            Assert.False(SlsNativeDepotIntegration.RemoveManagedApp(960990, config));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void InvalidDepotKeyCannotLeaveOrphanLibraryRegistration()
    {
        string root = Directory.CreateTempSubdirectory("luatools-sls-atomic-invalid-").FullName;
        try
        {
            string config = Path.Combine(root, "config.yaml");
            const string original = "API: yes\nAdditionalApps: []\n";
            File.WriteAllText(config, original);
            var invalid = Game() with
            {
                Entries = [new LuaEntry(960991, "bad-key", null, null, null)]
            };
            Assert.Throws<InvalidDataException>(() =>
                SlsNativeDepotIntegration.SyncManagedApp(960990, invalid, config));
            Assert.Equal(original, File.ReadAllText(config));
            Assert.False(File.Exists(config + ".luatools.bak"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

}
