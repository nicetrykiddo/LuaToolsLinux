using LuaToolsGui.Platform;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Downloads;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class StandaloneOverlayTests
{
    [Theory]
    [InlineData("save-preset", "save-preset")]
    [InlineData("delete-build", "delete-build")]
    [InlineData("rename-build", "rename-build")]
    [InlineData("edit-depot", "edit-depot:42:pin")]
    [InlineData("switch-build", "switch-build:abc")]
    [InlineData("set-overlay-setting", "set-overlay-setting:dns")]
    [InlineData("desktop-queue-control", "desktop-queue-control:abc:pause")]
    [InlineData("desktop-queue-fix", "desktop-queue-fix:abc:fix")]
    public void ReplyTargetsTheExactStoreControl(string action, string expected)
    {
        var request = new StandaloneOverlay.OverlayRequest(action, 105600, DepotId: 42,
            Setting: action == "edit-depot" ? "pin" : "dns", BuildHash: "abc",
            ItemId: "abc", FixId: "abc", Operation: action == "desktop-queue-fix" ? "fix" : "pause");
        Assert.Equal(expected, request.StatusKey);
    }

    [Fact]
    public void SteamTransferRefusesWorkerThatWillDieWithTheOverlay()
    {
        Assert.True(DesktopQueueCommandService.SharesSteamOverlayCgroup(
            "0::/user.slice/user-1000.slice/user@1000.service/app.slice/luatools-steam-session.service"));
        Assert.False(DesktopQueueCommandService.SharesSteamOverlayCgroup(
            "0::/user.slice/user-1000.slice/user@1000.service/app.slice/run-abc123.scope"));
        Assert.False(DesktopQueueCommandService.SharesSteamOverlayCgroup(null));
    }

    [Fact]
    public void SteamTransferWorkerLivesOutsideOverlaySystemdServiceGroup()
    {
        const string executable = "/usr/lib/luatools-linux/LuaTools";
        var scoped = StandaloneOverlay.BackgroundWorkerLaunchInfo(executable, independent: true);
        Assert.Equal("systemd-run", scoped.FileName);
        Assert.Equal(new[] { "--user", "--scope", "--collect", "--quiet", executable, "--minimized" },
            scoped.ArgumentList.ToArray());

        var direct = StandaloneOverlay.BackgroundWorkerLaunchInfo(executable, independent: false);
        Assert.Equal(executable, direct.FileName);
        Assert.Equal(["--minimized"], direct.ArgumentList.ToArray());
    }

    [Fact]
    public void FixCatalogSkipsMalformedRowsWithoutLosingValidResults()
    {
        var catalog = new LuaToolsGui.Models.DenuvoFixesResponse
        {
            Fixes = [null!, new() { Id = "bad", Title = null! }, new() { Title = "Missing ID" },
                new() { Id = new string('a', 129), Title = "Invalid ID" },
                new() { Id = "valid", Title = new string('t', 500), Description = new string('d', 2000) }]
        };
        var fix = Assert.Single(OverlayFixCatalog.ReadFixes(catalog));
        Assert.Equal("valid", fix.Id);
        Assert.Equal(200, fix.Title.Length);
        Assert.Equal(800, fix.Description!.Length);
    }

    [Theory]
    [InlineData("luatools://add/2406770", "add")]
    [InlineData("luatools://builds/2406770", "builds")]
    [InlineData("luatools://depot-download/2406770", "depot-download")]
    [InlineData("luatools://downloads/2406770", "downloads")]
    [InlineData("luatools://settings/2406770", "settings")]
    [InlineData("luatools://mode/2406770", "mode")]
    [InlineData("luatools://plugin/2406770", "plugin")]
    [InlineData("luatools://launch-options/2406770", "launch-options")]
    public void DesktopProtocolAcceptsAdvancedStoreNavigation(string uri, string action)
    {
        var parsed = ProtocolService.Parse(uri);
        Assert.Equal(action, parsed.Action);
        Assert.Equal(2406770L, parsed.AppId);
    }

    [Fact]
    public void StoreRoutesAdvancedActionsToDesktopPages()
    {
        var game = new StandaloneOverlay.GameState(2406770, "Bodycam", true, "2406770.lua",
            true, [], [], "Installed", 0, 0);
        foreach (var (action, target) in new[]
        {
            ("desktop-add", "add"), ("desktop-builds", "builds"),
            ("desktop-depot-download", "depot-download"),
            ("desktop-downloads", "downloads"),
            ("desktop-mode", "mode"), ("desktop-plugin", "plugin"),
            ("desktop-settings", "settings"), ("desktop-launch-options", "launch-options")
        })
        {
            Assert.True(StandaloneOverlay.TryGetGameActionUri(action, 2406770,
                [game], out string? uri));
            Assert.Equal($"luatools://{target}/2406770", uri);
        }
    }


    [Theory]
    [InlineData("luatools://depot-download/960990", false)]
    [InlineData("https://example.com/960990", true)]
    [InlineData("luatools://unrecognized/960990", true)]
    public void RejectsForwardingToUnavailableDesktopOrUnknownProtocol(string url, bool alive)
    {
        Assert.False(StandaloneOverlay.ForwardDesktopLinkToRunningApp(url, alive));
    }

    [Fact]
    public void RawDepotDownloadsRequireImportedLuaAndRemainDesktopNavigation()
    {
        var withoutLua = new StandaloneOverlay.GameState(
            960990, "Beyond: Two Souls", false, null, false, [], [], "NotStarted", 0, 0);
        Assert.False(StandaloneOverlay.TryGetGameActionUri(
            "desktop-depot-download", 960990, [withoutLua], out _));

        var withLua = withoutLua with { LuaFile = "960990.lua", LuaParsed = true };
        Assert.True(StandaloneOverlay.TryGetGameActionUri(
            "desktop-depot-download", 960990, [withLua], out var uri));
        Assert.Equal("luatools://depot-download/960990", uri);
        Assert.Equal("depot-download", ProtocolService.Parse(uri!).Action);
    }

    [Theory]
    [InlineData("desktop-downloads", "downloads")]
    [InlineData("desktop-settings", "settings")]
    [InlineData("desktop-mode", "mode")]
    [InlineData("desktop-plugin", "plugin")]
    [InlineData("fixes", "fix")]
    [InlineData("desktop-saves", "saves")]
    public void GlobalDesktopNavigationWorksWithoutTrackedGame(string action, string target)
    {
        Assert.True(StandaloneOverlay.TryGetGameActionUri(action, 1888660, [], out var uri));
        Assert.Equal($"luatools://{target}/1888660", uri);
        Assert.False(StandaloneOverlay.TryGetGameActionUri(action, 0, [], out _));
    }

    [Theory]
    [InlineData("library")]
    [InlineData("play")]
    [InlineData("install")]
    public void GameActionsRemainUnavailableForUnknownGame(string action)
    {
        Assert.False(StandaloneOverlay.TryGetGameActionUri(action, 1888660, [], out _));
    }

    [Theory]
    [InlineData("--type=renderer\0--remote-debugging-port=43111\0", 43111)]
    [InlineData("--remote-debugging-port=8080\0", 8080)]
    public void DiscoversOnlyExplicitSteamWebhelperDebugPort(string raw, int expected)
    {
        var ports = StandaloneOverlay.ParseCdpPorts(raw);
        Assert.Contains(expected, ports);
        Assert.Empty(StandaloneOverlay.ParseCdpPorts("--not-a-browser=43111\0"));
        Assert.Empty(StandaloneOverlay.ParseCdpPorts("--remote-debugging-port=80\0"));
    }

    [Fact]
    public async Task PollReusesKnownSteamPortAndItsTabResponse()
    {
        using var browser = new BrowserEndpoint(_ => """[{"url":"https://store.steampowered.com/app/105600/"}]""");
        using var http = new HttpClient(browser);
        var result = await StandaloneOverlay.ReadCdpSessionAsync(8080, http,
            () => throw new InvalidOperationException("Should not rediscover a healthy port."), CancellationToken.None);

        Assert.True(result.HasValue);
        var (port, tabs) = result.Value;
        using (tabs)
        {
            Assert.Equal(8080, port);
            Assert.Equal(1, tabs.RootElement.GetArrayLength());
        }
        Assert.Equal([8080], browser.PortRequests);
    }

    [Fact]
    public async Task PollRediscoversSteamAfterBrowserPortChanges()
    {
        using var browser = new BrowserEndpoint(port => port switch
        {
            8080 => throw new HttpRequestException("Steam browser closed."),
            8081 => "{}",
            _ => "[]",
        });
        using var http = new HttpClient(browser);
        var result = await StandaloneOverlay.ReadCdpSessionAsync(8080, http,
            () => [8080, 8081, 8765], CancellationToken.None);

        Assert.True(result.HasValue);
        var (port, tabs) = result.Value;
        using (tabs) Assert.Equal(0, tabs.RootElement.GetArrayLength());
        Assert.Equal(8765, port);
        Assert.Equal([8080, 8081, 8765], browser.PortRequests);
    }

    private sealed class BrowserEndpoint(Func<int, string> body) : HttpMessageHandler
    {
        internal List<int> PortRequests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            int port = request.RequestUri!.Port;
            PortRequests.Add(port);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(body(port)),
            });
        }
    }

    [Theory]
    [InlineData("Steam browser rejected Runtime.evaluate (-32000): Cannot find context with specified id")]
    [InlineData("Execution context was destroyed.")]
    [InlineData("Cannot find context with id 54")]
    public void StaleCefContextIsRecoverableAfterNavigation(string error)
    {
        Assert.True(StandaloneOverlay.IsMissingExecutionContext(error));
    }

    [Theory]
    [InlineData("Target closed")]
    [InlineData("Runtime.evaluate permission denied")]
    [InlineData("Steam browser response was too large")]
    public void UnrelatedBrowserFailuresAreNotSilentlyDiscarded(string error)
    {
        Assert.False(StandaloneOverlay.IsMissingExecutionContext(error));
    }

    [Fact]
    public void BrowserProtocolErrorsPreserveActionableReason()
    {
        using var payload = System.Text.Json.JsonDocument.Parse(
            """{"id":2,"error":{"code":-32000,"message":"Cannot find context with specified id"}}""");
        string reason = StandaloneOverlay.ExplainCdpError("Runtime.evaluate", payload.RootElement);
        Assert.Contains("-32000", reason);
        Assert.Contains("Cannot find context", reason);
        Assert.Contains("Runtime.evaluate", reason);
    }

    [Fact]
    public void LuaReplacementReviewShowsEffectivePinsWithoutExposingKeys()
    {
        string directory = Directory.CreateTempSubdirectory("luatools-lua-review-").FullName;
        try
        {
            string live = Path.Combine(directory, "100.lua");
            string source = Path.Combine(directory, "100 (1).lua");
            File.WriteAllText(live, "addappid(100)\naddappid(101)\nsetManifestid(105, \"111\")\n");
            File.WriteAllText(source,
                "addappid(100)\naddappid(102)\naddappid(105, 1, \"private-key\")\nsetManifestid(105, \"111\")\n");

            var review = Assert.IsType<OverlayLuaReplacement.Pending>(
                OverlayLuaReplacement.Prepare(source, live, 100, autoUpdate: true, out _)).Preview;
            Assert.Equal(new long[] { 102, 105 }, review.Added);
            Assert.Equal(new long[] { 101 }, review.Removed);
            Assert.Equal(new long[] { 105 }, review.ChangedPins);
            Assert.DoesNotContain("private-key", System.Text.Json.JsonSerializer.Serialize(review));
            Assert.Null(OverlayLuaReplacement.Prepare(source, live, 999, autoUpdate: true, out _));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void ZipReplacementUsesEmbeddedBuildNameAndSkipsReviewForManifestOnlyBundles()
    {
        string root = Directory.CreateTempSubdirectory("luatools-zip-review-").FullName;
        try
        {
            string live = Path.Combine(root, "100.lua");
            File.WriteAllText(live, """addappid(100)""");
            string zip = Path.Combine(root, "bundle.zip");
            using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            using (var entry = new StreamWriter(archive.CreateEntry("files/100_42.lua").Open()))
            {
                entry.WriteLine("addappid(100)");
                entry.WriteLine("""setManifestid(105, "111")""");
            }

            var review = Assert.IsType<OverlayLuaReplacement.Pending>(
                OverlayLuaReplacement.Prepare(zip, live, 100, autoUpdate: true, out bool onlyManifests));
            Assert.False(onlyManifests);
            Assert.True(review.IsBundle);
            Assert.Equal(new long[] { 105 }, review.Preview.ChangedPins);

            string manifestZip = Path.Combine(root, "100.zip");
            using (var archive = System.IO.Compression.ZipFile.Open(manifestZip, System.IO.Compression.ZipArchiveMode.Create))
                archive.CreateEntry("105_111.manifest");
            Assert.Null(OverlayLuaReplacement.Prepare(manifestZip, live, 100, autoUpdate: true, out onlyManifests));
            Assert.True(onlyManifests);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ManifestImportRejectsWrongIdentityAndAtomicallyRepairsInvalidCache()
    {
        string temp = Directory.CreateTempSubdirectory("luatools-manifest-").FullName;
        try
        {
            string cache = Directory.CreateDirectory(Path.Combine(temp, "cache")).FullName;
            string valid = Path.Combine(temp, "101_999.manifest");
            string wrongName = Path.Combine(temp, "102_999.manifest");
            byte[] manifest = [0xBE, 0x12, 0x48, 0x1F, 5, 0, 0, 0, 8, 101, 16, 0xE7, 0x07];
            File.WriteAllBytes(valid, manifest);
            File.WriteAllBytes(wrongName, manifest);

            Assert.True(LuaInstaller.InstallManifestFile(wrongName, cache).AnyFailed);
            Assert.Empty(Directory.EnumerateFiles(cache));

            string destination = Path.Combine(cache, Path.GetFileName(valid));
            File.WriteAllText(destination, "broken cache entry");
            Assert.Equal(1, LuaInstaller.InstallManifestFile(valid, cache).ManifestCount);
            Assert.True(ManifestFile.Matches(destination, 101, "999"));
            Assert.Equal(destination, Assert.Single(Directory.EnumerateFiles(cache)));
            Assert.Equal(1, LuaInstaller.InstallManifestFile(destination, cache).ManifestCount);
        }
        finally { Directory.Delete(temp, recursive: true); }
    }

    [Theory]
    [InlineData("library", 2406770, "Installed", "steam://nav/games/details/2406770")]
    [InlineData("steam-launch-options", 2406770, "Installed", "steam://gameproperties/2406770")]
    [InlineData("steam-launch-options", 2406770, "NotStarted", null)]
    [InlineData("workshop", 2406770, "Installed", "https://steamcommunity.com/app/2406770/workshop/")]
    [InlineData("desktop-saves", 2406770, "Installed", "luatools://saves/2406770")]
    [InlineData("fixes", 2406770, "Installed", "luatools://fix/2406770")]
    [InlineData("play", 2406770, "Installed", "steam://rungameid/2406770")]
    [InlineData("install", 2406770, "NotStarted", null)]
    [InlineData("uninstall", 2406770, "Installed", null)]
    [InlineData("uninstall", 2406770, "Downloading", null)]
    [InlineData("uninstall", 2406770, "Incomplete", null)]
    [InlineData("uninstall", 2406770, "NotStarted", null)]
    [InlineData("install", 2406770, "Downloading", null)]
    [InlineData("play", 2406770, "Incomplete", null)]
    [InlineData("store-versions", 2406770, "Installed", null)]
    [InlineData("store-other", 2406770, "Installed", null)]
    [InlineData("library", 1, "Installed", null)]
    [InlineData("steam://settings", 2406770, "Installed", null)]
    public void SteamActionRequiresAKnownGameAndSupportedState(string action, long id, string state,
        string? expectedUri)
    {
        StandaloneOverlay.GameState[] games =
        [
            new(2406770, "Bodycam", true, null, false, [], [], state, 0, 0),
        ];
        Assert.Equal(expectedUri is not null, StandaloneOverlay.TryGetGameActionUri(action, id, games, out var uri));
        Assert.Equal(expectedUri, uri);
    }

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
            Assert.Equal(folderExists && expected == "Installed",
                library.EnumerateInstalled().Any());
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EmptySteamAppmanifestIsNotAnInstalledGameEvenWithGhostFolder(bool folderExists)
    {
        string root = Directory.CreateTempSubdirectory("luatools-empty-appmanifest-").FullName;
        try
        {
            string steamRoot = Path.Combine(root, "steam");
            string steamapps = Path.Combine(steamRoot, "steamapps");
            Directory.CreateDirectory(steamapps);
            File.WriteAllText(Path.Combine(steamRoot, "steam.sh"), "#!/bin/sh\n");
            if (folderExists)
                Directory.CreateDirectory(Path.Combine(steamapps, "common", "Newton Farmer Kitten"));
            string luaDir = Path.Combine(steamRoot, "config", "stplug-in");
            Directory.CreateDirectory(luaDir);
            File.WriteAllText(Path.Combine(luaDir, "1888660.lua"), "addappid(1888660)\n");
            File.WriteAllText(Path.Combine(steamapps, "appmanifest_1888660.acf"), """
                "AppState"
                {
                    "appid" "1888660"
                    "name" "Mini Pipes"
                    "installdir" "Newton Farmer Kitten"
                    "StateFlags" "4"
                    "SizeOnDisk" "0"
                    "LastUpdated" "0"
                    "BytesToDownload" "0"
                    "BytesDownloaded" "0"
                    "BytesToStage" "0"
                    "BytesStaged" "0"
                    "InstalledDepots"
                    {
                    }
                }
                """);

            var settings = new SettingsService(root) { SteamPathOverride = steamRoot };
            var steam = new SteamService(settings, new LinuxPlatformService());
            var library = new SteamLibraryService(steam);
            var state = Assert.Single(StandaloneOverlay.ReadGames(steam, library));
            Assert.Equal("NotStarted", state.SteamInstallState);
            Assert.True(state.LuaImported);
            Assert.DoesNotContain(library.EnumerateInstalled(), game => game.AppId == 1888660);
            Assert.False(StandaloneOverlay.TryGetGameActionUri("play", 1888660,
                [state], out _));
            Assert.False(StandaloneOverlay.TryGetGameActionUri("install", 1888660,
                [state], out _));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void SteamLibraryTargetSelectionUsesStrictValveRoutes()
    {
        Assert.True(StandaloneOverlay.IsLibraryRoute("https://steamloopback.host/routes/"));
        Assert.True(StandaloneOverlay.IsLibraryRoute("https://steamloopback.host/routes/library/home"));
        Assert.True(StandaloneOverlay.IsLibraryShellPage("https://steamloopback.host/index.html?x=1"));
        Assert.False(StandaloneOverlay.IsLibraryShellPage("https://steamloopback.host.evil.com/index.html"));
        Assert.False(StandaloneOverlay.IsLibraryRoute("https://evil.example/routes/library/home"));
        Assert.False(StandaloneOverlay.IsLibraryRoute("https://steamloopback.host/routes/settings"));
        Assert.False(StandaloneOverlay.IsLibraryRoute("https://steamloopback.host.evil.com/routes/"));
    }

    [Fact]
    public void SteamShellCleanupRequiresExpectedSteamMetadata()
    {
        using var tabs = System.Text.Json.JsonDocument.Parse("""
            [
              {"title":"Steam","url":"about:blank?createflags=18&browserType=4","type":"page"},
              {"title":"tracker","url":"data:text/html,%3C!--tracking:abc:/library/app/105600--%3E"}
            ]
            """);
        Assert.True(StandaloneOverlay.IsLibraryShellTarget(tabs.RootElement[0]));
        Assert.False(StandaloneOverlay.IsLibraryShellTarget(tabs.RootElement[1]));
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
            string install = Path.Combine(steamapps, "common", "Example");
            Directory.CreateDirectory(install);
            Directory.CreateDirectory(luaDir);
            File.WriteAllText(Path.Combine(steamapps, "appmanifest_100.acf"), """
                "AppState"
                {
                    "appid" "100"
                    "name" "Example"
                    "installdir" "Example"
                    "StateFlags" "4"
                    "SizeOnDisk" "100"
                    "InstalledDepots"
                    {
                        "101" { "manifest" "998" }
                        "103" { "manifest" "1001" }
                    }
                }
                """);
            File.WriteAllText(Path.Combine(luaDir, "100.lua"), """
                addappid(100)
                addappid(101, 1, "private-key")
                setManifestid(101, "999")
                addappid(102, 1, "another-key")
                setManifestid(102, "1000")
                -- addappid(104, 1, "disabled-key")
                """);
            File.WriteAllText(Path.Combine(luaDir, "200.lua"), "addappid(200)\n");
            string cache = Path.Combine(steamRoot, "depotcache");
            Directory.CreateDirectory(cache);
            // Manifest metadata for depot 101 and manifest 999, encoded as protobuf varints.
            byte[] manifest = [0xBE, 0x12, 0x48, 0x1F, 5, 0, 0, 0, 8, 101, 16, 0xE7, 0x07];
            File.WriteAllBytes(Path.Combine(cache, "101_999.manifest"), manifest);
            File.WriteAllBytes(Path.Combine(cache, "102_1000.manifest"), manifest);
            string fixes = Path.Combine(install, ManifestJobFactory.FixRecordDir);
            Directory.CreateDirectory(fixes);
            File.WriteAllText(Path.Combine(fixes, "fix.json"), """
                {"appId":100,"fixId":"sample-fix","appliedAt":"2026-12-03T00:00:00Z",
                 "files":[{"relativePath":"example.txt","action":"added"}]}
                """);
            File.WriteAllText(Path.Combine(fixes, "wrong-app.json"), """
                {"appId":200,"fixId":"other","files":[{"relativePath":"example.txt","action":"added"}]}
                """);

            var settings = new SettingsService(root) { SteamPathOverride = steamRoot };
            var steam = new SteamService(settings, new LinuxPlatformService());
            var games = StandaloneOverlay.ReadGames(steam, new SteamLibraryService(steam));

            Assert.Equal(2, games.Length);
            var installed = Assert.Single(games, g => g.AppId == 100);
            Assert.Equal("Example", installed.Name);
            Assert.True(installed.SteamFilesPresent);
            Assert.True(installed.LuaImported);
            Assert.Equal("100.lua", installed.LuaFile);
            Assert.True(installed.LuaParsed);
            Assert.Equal(2, installed.PinnedManifests);
            Assert.Equal(1, installed.ValidPinnedManifests);
            Assert.True(installed.HasVersionMismatch);
            Assert.Equal(101, Assert.Single(installed.Depots, depot => depot.HasVersionMismatch).DepotId);
            Assert.False((installed with { SteamInstallState = "Downloading" }).HasVersionMismatch);
            Assert.Collection(installed.Depots,
                depot => Assert.Equal(new StandaloneOverlay.DepotState(101, "998", "999", "Pinned", "999", "Valid"), depot),
                depot => Assert.Equal(new StandaloneOverlay.DepotState(102, null, "1000", "Pinned", "1000", "Invalid"), depot),
                depot => Assert.Equal(new StandaloneOverlay.DepotState(103, "1001", null, "None", "1001", "Missing"), depot),
                depot => Assert.Equal(new StandaloneOverlay.DepotState(104, null, null, "Disabled", null, null), depot));
            Assert.Equal(new StandaloneOverlay.FixState("sample-fix", "2026-12-03T00:00:00Z", 1),
                Assert.Single(installed.Fixes));
            Assert.DoesNotContain("private-key", System.Text.Json.JsonSerializer.Serialize(installed));
            var details = new StandaloneOverlay.GameDetailCache();
            var tracked = Assert.Single(new SteamLibraryService(steam).EnumerateTracked());
            var now = DateTimeOffset.UtcNow;
            Assert.Single(details.Read(100, false, true, tracked, null, now).Fixes);
            File.Delete(Path.Combine(fixes, "fix.json"));
            Assert.Single(details.Read(100, false, true, tracked, null, now.AddSeconds(1)).Fixes);
            Assert.Empty(details.Read(100, true, true, tracked, null, now.AddSeconds(1)).Fixes);

            var pending = Assert.Single(games, g => g.AppId == 200);
            Assert.False(pending.SteamFilesPresent);
            Assert.Equal("NotStarted", pending.SteamInstallState);
            Assert.True(pending.LuaImported);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}
