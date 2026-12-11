using LuaToolsGui.Platform;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class LuaToolsCleanupTests
{
    [Fact]
    public void RemovesOnlySelectedLuaAndSavedBuildsWithoutTouchingSteamFiles()
    {
        string root = Directory.CreateTempSubdirectory("luatools-remove-").FullName;
        try
        {
            string steamRoot = Path.Combine(root, "steam");
            string plug = Path.Combine(steamRoot, "config", "stplug-in");
            string library = Path.Combine(steamRoot, "steamapps", "common", "Example");
            string vaultDir = Path.Combine(root, "vault");
            Directory.CreateDirectory(plug);
            Directory.CreateDirectory(library);
            File.WriteAllText(Path.Combine(steamRoot, "steam.sh"), "");
            File.WriteAllText(Path.Combine(plug, "105600.lua"), "addappid(105600)\n");
            File.WriteAllText(Path.Combine(plug, "200900.lua"), "addappid(200900)\n");
            File.WriteAllText(Path.Combine(library, "game.bin"), "keep actual game");
            string config = Path.Combine(root, "config.yaml");
            File.WriteAllText(config,
                "API: yes\nAdditionalApps:\n  - 105600\n  - 200900\nManifestPins:\n  105600:\n    locked: true\n    depots:\n      105601: \"999\"\n");
            var settings = new SettingsService(root) { SteamPathOverride = steamRoot };
            var steam = new SteamService(settings, new LinuxPlatformService());
            var vault = new LuaVault(() => plug, vaultDir);
            Assert.NotNull(vault.Capture(105600, Path.Combine(plug, "105600.lua"),
                LuaVariantKind.Default));
            Assert.True(vault.HasVariants(105600));
            string manifest = Path.Combine(steamRoot, "steamapps", "appmanifest_105600.acf");
            File.WriteAllText(manifest, """
                "AppState"
                {
                    "appid" "105600"
                    "installdir" "Example"
                    "StateFlags" "1026"
                    "BytesToDownload" "100"
                    "BytesDownloaded" "40"
                }
                """);
            Assert.Throws<IOException>(() => LuaToolsCleanup.Remove(105600, steam, vault,
                configOverride: config));
            Assert.True(vault.HasVariants(105600));
            Assert.True(File.Exists(Path.Combine(plug, "105600.lua")));
            Assert.Contains("  - 105600", File.ReadAllText(config));
            File.Delete(manifest);

            string result = LuaToolsCleanup.Remove(105600, steam, vault,
                configOverride: config);
            Assert.Contains("Restart Steam", result);
            Assert.False(File.Exists(Path.Combine(plug, "105600.lua")));
            Assert.True(File.Exists(Path.Combine(plug, "200900.lua")));
            Assert.Equal("keep actual game", File.ReadAllText(Path.Combine(library, "game.bin")));
            Assert.False(vault.HasVariants(105600));
            string text = File.ReadAllText(config);
            Assert.DoesNotContain("  - 105600", text);
            Assert.DoesNotContain("  105600:", text);
            Assert.Contains("  - 200900", text);
            Assert.StartsWith("No LuaTools Lua", LuaToolsCleanup.Remove(105600,
                steam, vault, configOverride: config));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(4294967296L)]
    public void RejectsInvalidIdentifiers(long appId)
    {
        string root = Directory.CreateTempSubdirectory("luatools-remove-id-").FullName;
        try
        {
            var settings = new SettingsService(root) { SteamPathOverride = root };
            var steam = new SteamService(settings, new LinuxPlatformService());
            var vault = new LuaVault(() => root, Path.Combine(root, "vault"));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                LuaToolsCleanup.Remove(appId, steam, vault,
                    configOverride: Path.Combine(root, "config.yaml")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
