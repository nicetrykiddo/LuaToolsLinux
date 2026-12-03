using LuaToolsGui.Platform;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class StandaloneOverlayTests
{
    [Fact]
    public void ShowsImportedLuaEvenBeforeSteamHasAnInstall()
    {
        string root = Path.Combine(Path.GetTempPath(), "luatools-overlay-" + Guid.NewGuid().ToString("N"));
        try
        {
            string steamRoot = Path.Combine(root, "steam");
            string steamapps = Path.Combine(steamRoot, "steamapps");
            string luaDir = Path.Combine(steamRoot, "config", "stplug-in");
            Directory.CreateDirectory(Path.Combine(steamapps, "common", "Example"));
            Directory.CreateDirectory(luaDir);
            File.WriteAllText(Path.Combine(steamapps, "appmanifest_100.acf"),
                "\"AppState\" { \"appid\" \"100\" \"name\" \"Example\" \"installdir\" \"Example\" }");
            File.WriteAllText(Path.Combine(luaDir, "100.lua"),
                "addappid(100)\naddappid(101, 1, \"key\")\nsetManifestid(101, \"999\")\n");
            File.WriteAllText(Path.Combine(luaDir, "200.lua"), "addappid(200)\n");

            var settings = new SettingsService(root) { SteamPathOverride = steamRoot };
            var steam = new SteamService(settings, new LinuxPlatformService());
            var games = StandaloneOverlay.ReadGames(steam, new SteamLibraryService(steam));

            Assert.Equal(2, games.Length);
            var installed = Assert.Single(games, g => g.AppId == 100);
            Assert.Equal("Example", installed.Name);
            Assert.True(installed.SteamFilesPresent);
            Assert.True(installed.LuaImported);
            Assert.Equal(1, installed.PinnedManifests);
            Assert.Equal(0, installed.ValidPinnedManifests);
            var pending = Assert.Single(games, g => g.AppId == 200);
            Assert.False(pending.SteamFilesPresent);
            Assert.True(pending.LuaImported);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}
