using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SteamContentHealthTests
{
    [Fact]
    public void ReportsZeroMountedDepotsAndOwnershipDenial()
    {
        string[] lines =
        [
            "[2026-12-27 03:16:11] AppID 960990 failed to update ownership ticket (Access Denied)",
            "[2026-12-27 03:16:21] AppID 960990 finished update, 0 mounted depots (BuildID 5117920) : ",
            "[2026-12-27 03:16:25] AppID 960990 state changed : Fully Installed,"
        ];
        string? problem = SteamContentHealth.Diagnose(lines, 960990);
        Assert.NotNull(problem);
        Assert.Contains("0 game depots", problem);
        Assert.Contains("Access Denied", problem);
    }

    [Fact]
    public void DoesNotMistakeAnotherAppOrActiveDownloadForFailure()
    {
        string[] lines =
        [
            "[2026-12-27 03:16:21] AppID 960990 finished update, 0 mounted depots (BuildID 5117920) : ",
            "[2026-12-27 03:16:22] AppID 532210 App update changed : Running Update,Downloading,Staging,"
        ];
        Assert.Null(SteamContentHealth.Diagnose(lines, 532210));
    }

    [Fact]
    public void SuccessfulNewerDepotMountClearsOldFailure()
    {
        string[] lines =
        [
            "[2026-12-27 03:16:11] AppID 960990 failed to update ownership ticket (Access Denied)",
            "[2026-12-27 03:16:21] AppID 960990 finished update, 0 mounted depots (BuildID 5117920) : ",
            "[2026-12-27 03:20:21] AppID 960990 finished update, 3 mounted depots (BuildID 5117921) : "
        ];
        Assert.Null(SteamContentHealth.Diagnose(lines, 960990));
    }

    [Fact]
    public void SuccessfulInstallWithLaterLaunchTicketWarningsIsNotReportedAsDownloadFailure()
    {
        string[] events =
        [
            "[2026-12-27 03:16:21] AppID 960990 finished update, 0 mounted depots (BuildID 5117920) : ",
            "[2026-12-29 02:37:25] AppID 960990 finished update, 1 mounted depots (BuildID 5117920) : 960991 (1913757105463724521),",
            "[2026-12-29 02:37:29] AppID 960990 scheduler finished : removed from schedule (result No Error, state 0xc)",
            "[2026-12-29 02:48:57] AppID 960990 state changed : Fully Installed,App Running,",
            "[2026-12-29 02:49:00] AppID 960990 failed to update ownership ticket (Access Denied)"
        ];
        Assert.Null(SteamContentHealth.Diagnose(events, 960990));
    }

    [Fact]
    public void LatestZeroDepotInstallOverridesEarlierSuccessfulOne()
    {
        string[] lines =
        [
            "[2026-12-27 02:16:21] AppID 960990 finished update, 3 mounted depots (BuildID 5117920) : ",
            "[2026-12-27 03:16:21] AppID 960990 finished update, 0 mounted depots (BuildID 5117921) : "
        ];
        Assert.Contains("0 game depots", SteamContentHealth.Diagnose(lines, 960990));
    }

    [Fact]
    public void NewDownloadDoesNotShowPreviousZeroDepotFailureAsCurrent()
    {
        string[] lines =
        [
            "[2026-12-27 03:16:21] AppID 960990 finished update, 0 mounted depots (BuildID 5117920) : ",
            "[2026-12-27 04:10:01] AppID 960990 state changed : Update Required,Update Queued,Update Running,",
            "[2026-12-27 04:10:02] AppID 960990 App update changed : Running Update,Downloading,Staging,"
        ];
        Assert.Null(SteamContentHealth.Diagnose(lines, 960990));
    }

    [Fact]
    public void DoesNotConfuseGameIdSubstringWithAnotherGame()
    {
        Assert.Null(SteamContentHealth.Diagnose(
            ["[2026-12-27 03:16:21] AppID 9609901 finished update, 0 mounted depots"], 960990));
    }
}
