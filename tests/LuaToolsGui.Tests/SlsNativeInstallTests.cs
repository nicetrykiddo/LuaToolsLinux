using LuaToolsGui.Platform;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SlsNativeInstallTests
{
    private const long GameId = 42424555;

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

    [Fact]
    public void RegistrationRepairsExistingListAndSavesOriginalBackup()
    {
        string root = Directory.CreateTempSubdirectory("luatools-repair-").FullName;
        try
        {
            string luaFile = Path.Combine(root, $"{GameId}.lua");
            File.WriteAllText(luaFile,
                $"addappid({GameId})\naddappid(42424556, 1, \"{new string('a', 64)}\")\n");
            var lua = Assert.IsType<LuaContents>(LuaFileParser.Parse(luaFile, GameId));
            string config = Path.Combine(root, "config.yaml");
            const string original = "API: yes\nPlugins: yes\nAdditionalApps:\n- 200900\n\n  - 1888660\n";
            File.WriteAllText(config, original);
            SlsGameRegistration.RegisterFile(config, GameId, lua);
            Assert.Equal(original, File.ReadAllText(config + ".luatools.bak"));
            string repaired = File.ReadAllText(config);
            SlsYamlValidation.Validate(repaired);
            Assert.Contains("AdditionalApps:\n  - 200900", repaired);
            Assert.Contains($"  - {GameId}", repaired);
            Assert.Contains("  - 1888660", repaired);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void InvalidSlsYamlNeverGetsReplacedWithMoreMalformedData()
    {
        string root = Directory.CreateTempSubdirectory("luatools-invalid-sls-yaml-").FullName;
        try
        {
            string file = Path.Combine(root, $"{GameId}.lua");
            File.WriteAllText(file,
                $"addappid({GameId})\naddappid(42424556, 1, \"{new string('a', 64)}\")\n");
            var lua = Assert.IsType<LuaContents>(LuaFileParser.Parse(file, GameId));
            string config = Path.Combine(root, "config.yaml");
            const string malformed = "API: yes\nDisableFamilyShareLock: no\n  - 200900\n";
            File.WriteAllText(config, malformed);
            Assert.Throws<InvalidDataException>(() =>
                SlsGameRegistration.RegisterFile(config, GameId, lua));
            Assert.Equal(malformed, File.ReadAllText(config));
            Assert.Throws<InvalidDataException>(() =>
                SlsManifestPinSync.UpdateConfig(config, GameId,
                    new Dictionary<long, ulong> { [42424556] = 998877UL }));
            Assert.Equal(malformed, File.ReadAllText(config));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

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
            Assert.Contains("Plugins: yes", changed.Text);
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

    [Fact]
    public void LuaAppTokensAreRegisteredWithoutActivatingCommentedBuildPins()
    {
        string root = Directory.CreateTempSubdirectory("luatools-token-pin-").FullName;
        try
        {
            string file = Path.Combine(root, $"{GameId}.lua");
            File.WriteAllText(file,
                $"addappid({GameId})\naddappid(42424556, 1, \"{new string('a', 64)}\")\n" +
                $"addtoken({GameId}, 1234567890123456789)\n" +
                $"-- addtoken(42424556, 888)\n" +
                "-- setManifestid(42424556, \"998877\")\n");
            var lua = Assert.IsType<LuaContents>(LuaFileParser.Parse(file, GameId));
            Assert.Equal(1234567890123456789UL, lua.AppTokens[GameId]);
            Assert.False(lua.AppTokens.ContainsKey(42424556));
            Assert.False(lua.HasActivePins);
            var prepared = SlsGameRegistration.Prepare("API: yes\nPlugins: no\n", GameId, lua);
            Assert.Contains($"  {GameId}: \"1234567890123456789\"", prepared.Text);
            Assert.Contains("Plugins: yes", prepared.Text);
            Assert.DoesNotContain("ManifestIds:", prepared.Text);
            Assert.Equal(0, prepared.ManifestCount);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData("Plugins: yes\n", false)]
    [InlineData("Plugins: no\n", true)]
    [InlineData("", true)]
    public void RegistrationEnablesRequiredSlsPluginsAndTracksRestart(string source, bool restartRequired)
    {
        string root = Directory.CreateTempSubdirectory("luatools-plugin-preserve-").FullName;
        try
        {
            string luaFile = Path.Combine(root, $"{GameId}.lua");
            File.WriteAllText(luaFile,
                $"addappid({GameId})\naddappid(42424556, 1, \"{new string('a', 64)}\")\n");
            var lua = Assert.IsType<LuaContents>(LuaFileParser.Parse(luaFile, GameId));
            var prepared = SlsGameRegistration.Prepare(source, GameId, lua);
            Assert.Contains("Plugins: yes", prepared.Text);
            Assert.Equal(restartRequired, prepared.RequiresPluginRestart);
            Assert.False(SlsGameRegistration.Prepare(prepared.Text, GameId, lua).RequiresPluginRestart);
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
            Assert.Contains("Plugins: yes", File.ReadAllText(config));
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
    public async Task ReloadProbeIgnoresStaleMessagesAndSeesNewConfigReload()
    {
        string root = Directory.CreateTempSubdirectory("luatools-reload-log-").FullName;
        try
        {
            string log = Path.Combine(root, "SLSsteam.log");
            File.WriteAllText(log, "[Notify] Config reloaded!\n");
            long start = Assert.IsType<long>(SlsConfigReloadProbe.Snapshot(log));
            Assert.False(SlsConfigReloadProbe.HasReloadSince(start, log));
            File.AppendAllText(log, "[Notify] Config reloaded!\n");
            Assert.True(await SlsConfigReloadProbe.WaitAsync(start, CancellationToken.None,
                log, TimeSpan.FromMilliseconds(100)));
            long after = Assert.IsType<long>(SlsConfigReloadProbe.Snapshot(log));
            Assert.False(await SlsConfigReloadProbe.WaitAsync(after, CancellationToken.None,
                log, TimeSpan.FromMilliseconds(30)));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void FailureDiagnosticsExposeStaleZeroByteAppmanifestWithoutDepotKey()
    {
        string root = Directory.CreateTempSubdirectory("luatools-native-diagnostics-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "steam.sh"), "");
            string luaPath = Path.Combine(root, $"{GameId}.lua");
            string key = new string('a', 64);
            File.WriteAllText(luaPath,
                $"addappid({GameId})\naddappid(42424556, 1, \"{key}\")\n" +
                "setManifestid(42424556, \"998877\")\n");
            var lua = Assert.IsType<LuaContents>(LuaFileParser.Parse(luaPath, GameId));
            string steamapps = Path.Combine(root, "steamapps");
            Directory.CreateDirectory(steamapps);
            File.WriteAllText(Path.Combine(steamapps, $"appmanifest_{GameId}.acf"), "");
            var steam = new SteamService(new SettingsService(root)
            {
                SteamPathOverride = root
            }, new LinuxPlatformService());
            var registration = new SlsGameRegistration.Prepared(
                "MRCIds:\n  998877: 123456789\n", 1, 0, 1);
            string result = NativeInstallDiagnostics.ForAttempt(
                GameId, "Missing configuration", registration, lua, steam);
            Assert.Contains("Steam appmanifest: zero bytes", result);
            Assert.Contains("Registered depots: 1", result);
            Assert.Contains("Pinned manifests with request codes: 1/1", result);
            Assert.Contains("Cached pinned manifests: 0/1", result);
            Assert.DoesNotContain("123456789", result);
            Assert.DoesNotContain(key, result);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void SteamInstallFailureLogIgnoresStaleAndUnrelatedFailures()
    {
        string root = Directory.CreateTempSubdirectory("luatools-steam-fail-log-").FullName;
        try
        {
            string logs = Path.Combine(root, "logs");
            Directory.CreateDirectory(logs);
            string path = Path.Combine(logs, "content_log.txt");
            File.WriteAllText(path, "[2026-12-06 19:32:32] Failed installing AppID 200900 (Missing configuration)\n");
            long start = SteamInstallFailureLog.Snapshot(root);
            File.AppendAllText(path, "[2026-12-06 19:32:34] Failed installing AppID 105600 (No subscription)\n");
            Assert.Null(SteamInstallFailureLog.ReadFailure(root, 200900, start));
            File.AppendAllText(path, "[2026-12-06 19:32:35] Failed installing AppID 200900 (No subscription)\n");
            Assert.Equal("No subscription", SteamInstallFailureLog.ReadFailure(root, 200900, start));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData("No subscription")]
    [InlineData("Missing configuration")]
    public async Task NativeHandoffReportsSteamRejection(string reason)
    {
        if (!OperatingSystem.IsLinux()) return;
        long appId = GameId + (reason == "No subscription" ? 201 : 202);
        string root = Directory.CreateTempSubdirectory("luatools-steam-rejected-").FullName;
        try
        {
            string plug = Path.Combine(root, "config", "stplug-in");
            string logs = Path.Combine(root, "logs");
            Directory.CreateDirectory(plug);
            Directory.CreateDirectory(logs);
            File.WriteAllText(Path.Combine(root, "steam.sh"), "");
            File.WriteAllText(Path.Combine(plug, $"{appId}.lua"),
                $"addappid({appId})\naddappid(42424556, 1, \"{new string('a', 64)}\")\n");
            string config = Path.Combine(root, "config.yaml");
            File.WriteAllText(config, "API: yes\nPlugins: no\n");
            string contentLog = Path.Combine(logs, "content_log.txt");
            File.WriteAllText(contentLog,
                $"[2026-12-06 19:00:00] Failed installing AppID {appId} (Missing configuration)\n");
            var steam = new SteamService(
                new SettingsService(root) { SteamPathOverride = root }, new LinuxPlatformService());
            var sent = new List<string>();
            var result = await SlsNativeInstall.RunAsync(appId, steam, CancellationToken.None,
                configOverride: config, readinessCheck: _ => Task.FromResult<string?>(null),
                commandSender: command =>
                {
                    sent.Add(command);
                    File.AppendAllText(contentLog,
                        $"[2026-12-06 19:32:32] Failed installing AppID {appId} ({reason})\n");
                },
                stateReader: _ => null, verificationWindow: TimeSpan.Zero);
            Assert.Equal(new[] { $"install|{appId}|0" }, sent);
            Assert.Equal("failed", result.Phase);
            Assert.Equal("Steam error: " + reason, result.Message);
            Assert.NotNull(result.Diagnostics);
            Assert.Contains("Steam result: " + reason, result.Diagnostics);
            Assert.Contains("Registered depots: 1", result.Diagnostics);
            Assert.Contains("Steam appmanifest: absent", result.Diagnostics);
            Assert.DoesNotContain(new string('a', 64), result.Diagnostics);
        }
        finally
        {
            File.Delete(Path.Combine(AppPaths.DataDir, "native-installs", $"{appId}.json"));
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LegacyStagedStatusIsDisplayedAsUnconfirmed()
    {
        long appId = GameId + 410;
        string folder = Path.Combine(AppPaths.DataDir, "native-installs");
        string path = Path.Combine(folder, $"{appId}.json");
        Directory.CreateDirectory(folder);
        try
        {
            var status = SlsNativeInstall.BuildStatus(appId, "staged",
                "SLSsteam received the request, but Steam download progress is not confirmed. Check Steam Downloads.");
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(status));
            var read = Assert.IsType<SlsNativeInstall.Status>(SlsNativeInstall.Read(appId));
            Assert.Equal("unconfirmed", read.Phase);
            Assert.Equal("No Steam download detected.", read.Message);
        }
        finally { File.Delete(path); }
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
