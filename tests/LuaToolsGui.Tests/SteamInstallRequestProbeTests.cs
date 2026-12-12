using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SteamInstallRequestProbeTests
{
    [Fact]
    public async Task SteamInstallDialogIsOpenedOnlyOnceWhenPending()
    {
        int dialogs = 0;
        var outcome = await SteamInstallRequestProbe.ExecuteAsync(
            () => { dialogs++; return Task.CompletedTask; },
            () => (SteamLibraryService.InstallState.NotStarted, 0L),
            0, CancellationToken.None, checks: 8, pollEvery: TimeSpan.Zero, retry: false);
        Assert.Equal(SteamInstallRequestProbe.Outcome.NoProgress, outcome);
        Assert.Equal(1, dialogs);
    }

    [Fact]
    public async Task FirstClickStartsWithoutDuplicateWhenSteamShowsProgress()
    {
        int sends = 0, observations = 0;
        var result = await SteamInstallRequestProbe.ExecuteAsync(
            () => sends++,
            () => (++observations >= 2
                ? SteamLibraryService.InstallState.Downloading
                : SteamLibraryService.InstallState.NotStarted, 0L),
            0, CancellationToken.None,
            checks: 10, retryAfter: 3, pollEvery: TimeSpan.Zero);
        Assert.Equal(SteamInstallRequestProbe.Outcome.DownloadStarted, result);
        Assert.Equal(1, sends);
    }

    [Fact]
    public async Task OnlyOneRetryAfterNoProgress()
    {
        int sends = 0, retries = 0;
        var result = await SteamInstallRequestProbe.ExecuteAsync(
            () => sends++, () => (SteamLibraryService.InstallState.NotStarted, 0L),
            0, CancellationToken.None, () => retries++,
            checks: 10, retryAfter: 3, pollEvery: TimeSpan.Zero);
        Assert.Equal(SteamInstallRequestProbe.Outcome.NoProgress, result);
        Assert.Equal(2, sends);
        Assert.Equal(1, retries);
    }

    [Fact]
    public async Task RetryRecoversMissingFirstRequestButNotInstalledGames()
    {
        int sends = 0;
        var result = await SteamInstallRequestProbe.ExecuteAsync(
            () => sends++,
            () => (sends == 2 ? SteamLibraryService.InstallState.Staging :
                SteamLibraryService.InstallState.NotStarted, 0L),
            0, CancellationToken.None, checks: 10, retryAfter: 3, pollEvery: TimeSpan.Zero);
        Assert.Equal(SteamInstallRequestProbe.Outcome.DownloadStarted, result);
        Assert.Equal(2, sends);

        sends = 0;
        result = await SteamInstallRequestProbe.ExecuteAsync(
            () => sends++,
            () => (SteamLibraryService.InstallState.Installed, 0L),
            0, CancellationToken.None, checks: 10, retryAfter: 3, pollEvery: TimeSpan.Zero);
        Assert.Equal(SteamInstallRequestProbe.Outcome.AlreadyInstalled, result);
        Assert.Equal(0, sends);
    }

    [Fact]
    public async Task SlowSteamPreparationDoesNotTriggerAnEarlyRetry()
    {
        int sends = 0, observations = 0;
        var result = await SteamInstallRequestProbe.ExecuteAsync(
            () => sends++,
            () => (++observations >= 54 ? SteamLibraryService.InstallState.Downloading :
                SteamLibraryService.InstallState.NotStarted, 0L),
            0, CancellationToken.None, pollEvery: TimeSpan.Zero);

        Assert.Equal(SteamInstallRequestProbe.Outcome.DownloadStarted, result);
        Assert.Equal(1, sends);
    }
    [Fact]
    public async Task DoesNotRetryWhenSteamExitsMidRequest()
    {
        int requests = 0, runningChecks = 0;
        var outcome = await SteamInstallRequestProbe.ExecuteAsync(
            () => requests++,
            () => (SteamLibraryService.InstallState.NotStarted, 0L),
            0, CancellationToken.None, pollEvery: TimeSpan.Zero,
            isSteamRunning: () => ++runningChecks == 1);

        Assert.Equal(SteamInstallRequestProbe.Outcome.SteamExited, outcome);
        Assert.Equal(1, requests);
    }
}
