using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SteamInstallFallbackTests
{
    [Fact]
    public void ZeroDepotReportRemainsAVisibleNativeInstallFailure()
    {
        var report = SteamContentHealth.Diagnose(
            [
                "[2026-12-27 03:13:23] AppID 960990 failed to update ownership ticket (Access Denied)",
                "[2026-12-27 03:13:44] AppID 960990 finished update, 0 mounted depots (BuildID 5117920) :"
            ], 960990);
        Assert.NotNull(report);
        Assert.Contains("0 game depots", report);
        Assert.Contains("Access Denied", report);
    }
    [Fact]
    public void JustFinishedZeroDepotInstallIsNotReportedAsSuccess()
    {
        var tracked = new SteamLibraryService.TrackedGame(
            960990, "Test game", "/steam/common/Test", true,
            SteamLibraryService.InstallState.Installed, 0, 0,
            new Dictionary<long, string>());
        var warning = SteamContentHealth.Diagnose(
            ["[2026-12-29 12:00:00] AppID 960990 finished update, 0 mounted depots (BuildID 99) :"],
            960990);

        var result = SteamInstallCoordinator.InterpretOutcome(
            SteamInstallRequestProbe.Outcome.AlreadyInstalled, tracked, true, warning);

        Assert.False(result.Acknowledged);
        Assert.False(result.AlreadyInstalled);
        Assert.Contains("0 game depots", result.Message);
        Assert.Equal("/steam/common/Test", result.Destination);
    }

    [Fact]
    public void SuccessfulNativeInstallStillReportsInstalled()
    {
        var tracked = new SteamLibraryService.TrackedGame(
            960990, "Test game", "/steam/common/Test", true,
            SteamLibraryService.InstallState.Installed, 128, 128,
            new Dictionary<long, string> { [960991] = "123456" });
        var result = SteamInstallCoordinator.InterpretOutcome(
            SteamInstallRequestProbe.Outcome.AlreadyInstalled, tracked, true,
            "An old zero-depot log entry");

        Assert.True(result.Acknowledged);
        Assert.True(result.AlreadyInstalled);
    }

    [Fact]
    public void InProgressDownloadIsNeverMarkedInstalled()
    {
        var tracked = new SteamLibraryService.TrackedGame(
            960990, "Test game", "/steam/common/Test", true,
            SteamLibraryService.InstallState.Downloading, 128, 1024,
            new Dictionary<long, string>());
        var result = SteamInstallCoordinator.InterpretOutcome(
            SteamInstallRequestProbe.Outcome.DownloadStarted, tracked, false,
            "An old zero-depot log entry");

        Assert.True(result.Acknowledged);
        Assert.False(result.AlreadyInstalled);
    }

}
