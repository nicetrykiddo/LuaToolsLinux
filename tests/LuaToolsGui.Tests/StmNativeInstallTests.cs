using LuaToolsGui.Platform;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class StmNativeInstallTests
{
    [Theory]
    [InlineData(0, "Game added and native download started in Steam!", "started")]
    [InlineData(0, "Game added and fully installed in Steam!", "installed")]
    [InlineData(1, "Game added, but Steam has not started the download yet.", "staged")]
    [InlineData(0, "Staged: config=true install=true", "staged")]
    [InlineData(2, "Some failure", "failed")]
    public void ResultsNeverConfuseStagingWithCompletedDownloads(
        int exitCode, string output, string expectedPhase)
    {
        var state = StmNativeInstall.Interpret(2406770, exitCode, output, "");
        Assert.Equal(expectedPhase, state.Phase);
        Assert.Equal(2406770, state.AppId);
        Assert.False(string.IsNullOrWhiteSpace(state.Message));
    }

    [Fact]
    public void ReportsActualBlockingSetupReasonInsteadOfGenericExitCode()
    {
        const string output = "Setup readiness:\n  x 1. Native Steam API unavailable\n" +
            "       Running Steam cannot receive native install commands.\n" +
            "  ✖ Setup incomplete; native install was not started.\n";
        var result = StmNativeInstall.Interpret(1888660, 2, output, "");
        Assert.Equal("failed", result.Phase);
        Assert.Contains("Native Steam API unavailable", result.Message);
        Assert.Contains("cannot receive native install commands", result.Message);
        Assert.DoesNotContain("Check the STM diagnostics", result.Message);
    }

    [Fact]
    public void RedactsSensitiveValuesInNativeFailureStatus()
    {
        string failure = "  ✖ Authentication failed: token=super_secret123 password:secret";
        var result = StmNativeInstall.Interpret(1888660, 2, failure, "");
        Assert.Equal("failed", result.Phase);
        Assert.DoesNotContain("super_secret123", result.Message);
        Assert.DoesNotContain("password:secret", result.Message);
        Assert.Contains("[redacted]", result.Message);
    }

    [Fact]
    public void RecognizesAnsiColoredSetupBlocker()
    {
        string output = "  \\u001b[31mx\\u001b[0m 1. Steam integration is missing\\n" +
            "      Restart with the configured wrapper.\\n";
        output = output.Replace("\\u001b", "\u001b").Replace("\\n", "\n");
        Assert.Contains("Steam integration is missing", StmNativeInstall.FailureReason(output, ""));
    }

    [Fact]
    public async Task StagesExactlyInstalledLuaThroughArgumentListAndSharesStatus()
    {
        if (!OperatingSystem.IsLinux()) return;
        const long appId = 42424555;
        string root = Directory.CreateTempSubdirectory("luatools-stm-bridge-").FullName;
        string statusPath = Path.Combine(AppPaths.DataDir, "native-installs", $"{appId}.json");
        try
        {
            string steamRoot = Path.Combine(root, "steam");
            string plug = Path.Combine(steamRoot, "config", "stplug-in");
            Directory.CreateDirectory(plug);
            File.WriteAllText(Path.Combine(steamRoot, "steam.sh"), "#!/bin/sh\n");
            string lua = Path.Combine(plug, $"{appId}.lua");
            File.WriteAllText(lua, $"addappid({appId})\n");
            string outputFile = Path.Combine(root, "argv");
            string fakeStm = Path.Combine(root, "stm");
            File.WriteAllText(fakeStm,
                $"#!/bin/sh\nprintf '%s\\n' \"$@\" > '{outputFile}'\nprintf 'Game added and native download started in Steam!\\n'\n");
            File.SetUnixFileMode(fakeStm, UnixFileMode.UserRead | UnixFileMode.UserWrite |
                UnixFileMode.UserExecute);

            var settings = new SettingsService(root) { SteamPathOverride = steamRoot };
            var steam = new SteamService(settings, new LinuxPlatformService());
            var result = await StmNativeInstall.RunAsync(appId, steam, CancellationToken.None, fakeStm,
                _ => Task.FromResult<string?>(null));
            Assert.Equal("started", result.Phase);
            Assert.Equal(new[] { "add", lua, "--lock", "--install" }, File.ReadAllLines(outputFile));
            Assert.Equal("started", StmNativeInstall.Read(appId)?.Phase);
            Assert.Contains(StmNativeInstall.Snapshot(), x => x.AppId == appId);
            Assert.True(StmNativeInstall.ClearStatus(appId));
            Assert.Null(StmNativeInstall.Read(appId));
            Assert.DoesNotContain(StmNativeInstall.Snapshot(), x => x.AppId == appId);
        }
        finally
        {
            File.Delete(statusPath);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task FailsBeforeInvokingInstallerWhenSteamSessionIsNotReady()
    {
        if (!OperatingSystem.IsLinux()) return;
        const long appId = 42424556;
        string root = Directory.CreateTempSubdirectory("luatools-stm-preflight-").FullName;
        string statusPath = Path.Combine(AppPaths.DataDir, "native-installs", $"{appId}.json");
        try
        {
            string plug = Path.Combine(root, "config", "stplug-in");
            Directory.CreateDirectory(plug);
            File.WriteAllText(Path.Combine(root, "steam.sh"), "");
            File.WriteAllText(Path.Combine(plug, $"{appId}.lua"), $"addappid({appId})");
            var settings = new SettingsService(root) { SteamPathOverride = root };
            var steam = new SteamService(settings, new LinuxPlatformService());
            var result = await StmNativeInstall.RunAsync(appId, steam, CancellationToken.None,
                "/does-not-need-to-exist/stm", _ => Task.FromResult<string?>(
                    "Steam is running without its native integration hook."));
            Assert.Equal("failed", result.Phase);
            Assert.Contains("without its native integration", result.Message);
            Assert.Equal("failed", StmNativeInstall.Read(appId)?.Phase);
        }
        finally
        {
            File.Delete(statusPath);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void RejectsMissingImportedLuaBeforeInvokingAnyInstaller()
    {
        string root = Directory.CreateTempSubdirectory("luatools-stm-no-lua-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "steam.sh"), "");
            var settings = new SettingsService(root) { SteamPathOverride = root };
            var steam = new SteamService(settings, new LinuxPlatformService());
            Assert.Null(StmNativeInstall.ImportedLuaPath(steam, 2406770));
            Assert.Null(StmNativeInstall.ImportedLuaPath(steam, 0));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
