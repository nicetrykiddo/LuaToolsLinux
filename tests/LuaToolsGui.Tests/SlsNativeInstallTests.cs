using LuaToolsGui.Platform;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SlsNativeInstallTests
{
    private const long GameId = 42424555;

    [Fact]
    public void RegistersKeysManifestsAndDlcWithoutDestroyingExistingConfiguration()
    {
        string root = Directory.CreateTempSubdirectory("luatools-registration-").FullName;
        try
        {
            string luaFile = Path.Combine(root, $"{GameId}.lua");
            File.WriteAllText(luaFile,
                $"addappid({GameId})\naddappid(42424556, 1, \"{new string('a', 64)}\")\n" +
                "setManifestid(42424556, \"998877\")\naddappid(42424557)\n");
            var lua = Assert.IsType<LuaContents>(LuaFileParser.Parse(luaFile, GameId));
            const string existing = "API: no\nPlugins: no\nCustomSetting: keep\nAdditionalApps:\n  - 123\n";
            var changed = SlsGameRegistration.Prepare(existing, GameId, lua);
            Assert.Contains("API: yes", changed.Text);
            Assert.Contains("Plugins: no", changed.Text);
            Assert.Contains("CustomSetting: keep", changed.Text);
            Assert.Contains("  - 123", changed.Text);
            Assert.Contains($"  - {GameId}", changed.Text);
            Assert.Contains("  - 42424557", changed.Text);
            Assert.Contains("AdditionalDepots:", changed.Text);
            Assert.Contains("  - 42424556", changed.Text);
            Assert.Contains("DecryptionKeys:", changed.Text);
            Assert.Contains(new string('a', 64), changed.Text);
            Assert.Contains("ManifestIds:", changed.Text);
            Assert.Contains("998877", changed.Text);
            Assert.Equal(1, changed.DepotCount);
            Assert.Equal(1, changed.ManifestCount);
            Assert.Equal(1, changed.DlcCount);
            Assert.Equal(changed.Text, SlsGameRegistration.Prepare(changed.Text, GameId, lua).Text);
            string removed = SlsGameRegistration.RemoveRegistration(changed.Text, GameId);
            Assert.DoesNotContain($"  - {GameId}\n", removed);
            Assert.Contains("  - 123", removed);
            Assert.Contains("DecryptionKeys:", removed);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData("Plugins: yes\n", "Plugins: yes")]
    [InlineData("Plugins: no\n", "Plugins: no")]
    [InlineData("", null)]
    public void RegistrationPreservesExistingPluginSetting(string source, string? expected)
    {
        string root = Directory.CreateTempSubdirectory("luatools-plugin-preserve-").FullName;
        try
        {
            string luaFile = Path.Combine(root, $"{GameId}.lua");
            File.WriteAllText(luaFile,
                $"addappid({GameId})\naddappid(42424556, 1, \"{new string('a', 64)}\")\n");
            var lua = Assert.IsType<LuaContents>(LuaFileParser.Parse(luaFile, GameId));
            string updated = SlsGameRegistration.Prepare(source, GameId, lua).Text;
            if (expected is null)
                Assert.DoesNotContain("Plugins:", updated);
            else
                Assert.Contains(expected, updated);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ConflictingKeysFailWithoutMutatingExistingConfiguration()
    {
        string root = Directory.CreateTempSubdirectory("luatools-registration-conflict-").FullName;
        try
        {
            string luaFile = Path.Combine(root, $"{GameId}.lua");
            File.WriteAllText(luaFile,
                $"addappid({GameId})\naddappid(42424556, 1, \"{new string('a', 64)}\")\n");
            var lua = Assert.IsType<LuaContents>(LuaFileParser.Parse(luaFile, GameId));
            string config = Path.Combine(root, "config.yaml");
            string old = "API: no\nDecryptionKeys:\n  42424556: \"" + new string('b', 64) + "\"\n";
            File.WriteAllText(config, old);
            Assert.Throws<InvalidDataException>(() =>
                SlsGameRegistration.RegisterFile(config, GameId, lua));
            Assert.Equal(old, File.ReadAllText(config));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData("AdditionalApps: [123]", "unsupported inline YAML")]
    [InlineData("API: no\nAPI: no", "repeats setting API")]
    [InlineData("AdditionalApps:\nAdditionalApps:", "repeats section AdditionalApps")]
    public void RejectsAmbiguousSlssteamYamlWithoutSilentlyDuplicatingKeys(
        string source, string reason)
    {
        string root = Directory.CreateTempSubdirectory("luatools-yaml-").FullName;
        try
        {
            string luaFile = Path.Combine(root, $"{GameId}.lua");
            File.WriteAllText(luaFile,
                $"addappid({GameId})\naddappid(42424556, 1, \"{new string('a', 64)}\")\n");
            var lua = Assert.IsType<LuaContents>(LuaFileParser.Parse(luaFile, GameId));
            var error = Assert.Throws<InvalidDataException>(() =>
                SlsGameRegistration.Prepare(source, GameId, lua));
            Assert.Contains(reason, error.Message);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task HandoffUsesSlssteamCommandsAndOnlyReportsObservedDownloadProgress()
    {
        if (!OperatingSystem.IsLinux()) return;
        string root = Directory.CreateTempSubdirectory("luatools-native-handoff-").FullName;
        try
        {
            string steamRoot = Path.Combine(root, "steam");
            string plug = Path.Combine(steamRoot, "config", "stplug-in");
            Directory.CreateDirectory(plug);
            File.WriteAllText(Path.Combine(steamRoot, "steam.sh"), "");
            File.WriteAllText(Path.Combine(plug, $"{GameId}.lua"),
                $"addappid({GameId})\naddappid(42424556, 1, \"{new string('a', 64)}\")\n" +
                "setManifestid(42424556, \"998877\")\n");
            string config = Path.Combine(root, "config.yaml");
            File.WriteAllText(config, "API: no\nPlugins: no\n");
            var settings = new SettingsService(root) { SteamPathOverride = steamRoot };
            var steam = new SteamService(settings, new LinuxPlatformService());
            var sent = new List<string>();
            var result = await SlsNativeInstall.RunAsync(GameId, steam, CancellationToken.None,
                configOverride: config,
                readinessCheck: _ => Task.FromResult<string?>(null),
                commandSender: sent.Add,
                stateReader: _ => SteamLibraryService.InstallState.Downloading,
                verificationWindow: TimeSpan.Zero);
            Assert.Equal("started", result.Phase);
            Assert.Equal(new[] { $"install|{GameId}|0" }, sent);
            Assert.Contains("Plugins: no", File.ReadAllText(config));
            Assert.Contains("AdditionalApps:", File.ReadAllText(config));
            Assert.Equal("started", SlsNativeInstall.Read(GameId)?.Phase);
            Assert.Contains(SlsNativeInstall.Snapshot(), x => x.AppId == GameId);
            Assert.True(SlsNativeInstall.ClearStatus(GameId));
            Assert.Null(SlsNativeInstall.Read(GameId));
        }
        finally
        {
            File.Delete(Path.Combine(AppPaths.DataDir, "native-installs", $"{GameId}.json"));
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ADeliveredCommandIsNotMistakenForAStartedDownload()
    {
        if (!OperatingSystem.IsLinux()) return;
        long appId = GameId + 12;
        string root = Directory.CreateTempSubdirectory("luatools-unconfirmed-").FullName;
        try
        {
            string plug = Path.Combine(root, "config", "stplug-in");
            Directory.CreateDirectory(plug);
            File.WriteAllText(Path.Combine(root, "steam.sh"), "");
            File.WriteAllText(Path.Combine(plug, $"{appId}.lua"),
                $"addappid({appId})\naddappid(42424567, 1, \"{new string('c', 64)}\")\n");
            string config = Path.Combine(root, "config.yaml");
            File.WriteAllText(config, "API: no\n");
            var settings = new SettingsService(root) { SteamPathOverride = root };
            var steam = new SteamService(settings, new LinuxPlatformService());
            var result = await SlsNativeInstall.RunAsync(appId, steam, CancellationToken.None,
                configOverride: config, readinessCheck: _ => Task.FromResult<string?>(null),
                commandSender: _ => { }, stateReader: _ => null,
                verificationWindow: TimeSpan.Zero);
            Assert.Equal("unconfirmed", result.Phase);
            Assert.Equal("No Steam download detected.", result.Message);
            Assert.DoesNotContain("started downloading", result.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(Path.Combine(AppPaths.DataDir, "native-installs", $"{appId}.json"));
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void PipeCommandsRejectInvalidIdsAndCommandInjection()
    {
        Assert.Equal("install|1888660|0", SlsSteamPipe.InstallCommand(1888660));
        Assert.Equal("uninstall|1888660", SlsSteamPipe.UninstallCommand(1888660));
        Assert.Equal("getcompat|1888660", SlsSteamPipe.CompatibilityCommand(1888660));
        Assert.Equal("setcompat|1888660|proton_experimental",
            SlsSteamPipe.CompatibilityCommand(1888660, "proton_experimental"));
        Assert.Throws<ArgumentOutOfRangeException>(() => SlsSteamPipe.InstallCommand(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => SlsSteamPipe.UninstallCommand(-1));
        Assert.Throws<ArgumentException>(() =>
            SlsSteamPipe.CompatibilityCommand(1888660, "proton\nuninstall|123"));
    }

    [Fact]
    public void PipeSendsOneCommandToRegularEndpointAndRejectsSymlinks()
    {
        if (!OperatingSystem.IsLinux()) return;
        string root = Directory.CreateTempSubdirectory("luatools-pipe-").FullName;
        try
        {
            string api = Path.Combine(root, "SLSsteam.API");
            File.WriteAllText(api, "old data\n");
            SlsSteamPipe.Send("reloadlua", api);
            Assert.Equal("reloadlua\n", File.ReadAllText(api));
            string link = Path.Combine(root, "linked.API");
            File.CreateSymbolicLink(link, api);
            Assert.Throws<IOException>(() => SlsSteamPipe.Send("install|1888660|0", link));
            Assert.Equal("reloadlua\n", File.ReadAllText(api));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void UninstallUsesNativeApiWithoutRemovingImportedLua()
    {
        var sent = new List<string>();
        var message = SlsNativeInstall.RequestUninstall(1888660, commandSender: sent.Add);
        Assert.Equal(new[] { "uninstall|1888660" }, sent);
        Assert.Contains("Imported Lua remains", message);
    }
}
