using LuaToolsGui.Platform;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SlsConfigurationTests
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
    public void SwitchesOnlyTheVerifiedManifestAndPreservesOtherConfiguration()
    {
        var paths = Directory.CreateTempSubdirectory();
        try
        {
            long depot = 42424556;
            string luaPath = Path.Combine(paths.FullName, "game.lua");
            const string oldManifest = "3682289723492604685";
            const string latestManifest = "1046445221056998967";
            File.WriteAllText(luaPath, $"addappid({GameId})\naddappid({depot}, 1, \"{new string('a', 64)}\")\n" +
                $"setManifestid({depot}, \"{oldManifest}\")\n");
            var lua = Assert.IsType<LuaContents>(LuaFileParser.Parse(luaPath, GameId));
            string config = Path.Combine(paths.FullName, "config.yaml");
            string original = $"API: yes\nPlugins: yes\nAdditionalApps:\n  - {GameId}\n" +
                $"AdditionalDepots:\n  - {depot}\nDecryptionKeys:\n  {depot}: \"{new string('a', 64)}\"\n" +
                $"ManifestIds:\n  {depot}: \"{latestManifest}\" # selected\n  99: \"1234\"\n" +
                "AppTokens:\n  11: \"1000\"\n";
            File.WriteAllText(config, original);

            var conflict = Assert.Throws<SlsGameRegistration.ManifestConflictException>(() =>
                SlsGameRegistration.RegisterFile(config, GameId, lua, new HashSet<long> { 99 }));
            Assert.Equal(depot, conflict.DepotId);
            Assert.Equal(original, File.ReadAllText(config));

            var accepted = SlsGameRegistration.RegisterFile(config, GameId, lua, new HashSet<long> { depot });
            Assert.True(accepted.ConfigChanged);
            Assert.Equal(original.Replace(latestManifest, oldManifest), File.ReadAllText(config));
            Assert.False(SlsGameRegistration.RegisterFile(config, GameId, lua).ConfigChanged);
        }
        finally { paths.Delete(recursive: true); }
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
    public async Task RegistrationWaitsForWatcherWhenLoggingIsAvailable()
    {
        var root = Directory.CreateTempSubdirectory("luatools-config-ack-");
        string log = Path.Combine(root.FullName, "SLSsteam.log");
        try
        {
            File.WriteAllText(log, "started\n");
            long offset = new FileInfo(log).Length;
            Assert.True(await SlsConfigReloadProbe.ConfirmConfigAsync(null, false, CancellationToken.None, log));
            Assert.False(await SlsConfigReloadProbe.ConfirmConfigAsync(offset, true, CancellationToken.None, log,
                TimeSpan.Zero));
            File.AppendAllText(log, "Config reloaded!\n");
            Assert.True(await SlsConfigReloadProbe.ConfirmConfigAsync(offset, true, CancellationToken.None, log));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task RegistrationCanProceedWithoutAnSlsLog()
    {
        string missingLog = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "SLSsteam.log");
        long? snapshot = SlsConfigReloadProbe.Snapshot(missingLog);
        Assert.Null(snapshot);
        Assert.True(await SlsConfigReloadProbe.ConfirmConfigAsync(snapshot, true, CancellationToken.None, missingLog));

        using var cancellation = new CancellationTokenSource();
        var waiting = SlsConfigReloadProbe.ConfirmConfigAsync(snapshot, true, cancellation.Token, missingLog);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
    }

}
