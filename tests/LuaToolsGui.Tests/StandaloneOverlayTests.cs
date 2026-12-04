using LuaToolsGui.Platform;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class StandaloneOverlayTests
{
    [Theory]
    [InlineData(4, 0, 0, 0, 0, true, "Installed")]
    [InlineData(4, 25, 100, 0, 0, true, "Downloading")]
    [InlineData(1026, 25, 100, 0, 0, false, "Downloading")]
    [InlineData(1026, 100, 100, 10, 100, true, "Staging")]
    [InlineData(4, 0, 0, 0, 0, false, "Incomplete")]
    public void ReportsSteamProgressBeforeAndAfterGameFilesAppear(
        int flags, int downloaded, int total, int staged, int stageTotal, bool folderExists, string expected)
    {
        string root = Path.Combine(Path.GetTempPath(), "luatools-overlay-" + Guid.NewGuid().ToString("N"));
        try
        {
            string steamRoot = Path.Combine(root, "steam");
            string steamapps = Path.Combine(steamRoot, "steamapps");
            Directory.CreateDirectory(steamapps);
            if (folderExists)
                Directory.CreateDirectory(Path.Combine(steamapps, "common", "Example"));

            File.WriteAllText(Path.Combine(steamapps, "appmanifest_100.acf"), $$"""
                "AppState"
                {
                    "appid" "100"
                    "installdir" "Example"
                    "StateFlags" "{{flags}}"
                    "SizeOnDisk" "100"
                    "BytesDownloaded" "{{downloaded}}"
                    "BytesToDownload" "{{total}}"
                    "BytesStaged" "{{staged}}"
                    "BytesToStage" "{{stageTotal}}"
                }
                """);
            var settings = new SettingsService(root) { SteamPathOverride = steamRoot };
            var steam = new SteamService(settings, new LinuxPlatformService());
            var library = new SteamLibraryService(steam);

            var game = Assert.Single(StandaloneOverlay.ReadGames(steam, library));
            Assert.Equal(expected, game.SteamInstallState);
            Assert.Equal(downloaded, game.BytesDownloaded);
            Assert.Equal(total, game.BytesToDownload);
            Assert.Equal(folderExists, game.SteamFilesPresent);
            Assert.Equal(folderExists, library.EnumerateInstalled().Any());
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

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
            Assert.Equal("NotStarted", pending.SteamInstallState);
            Assert.True(pending.LuaImported);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}
