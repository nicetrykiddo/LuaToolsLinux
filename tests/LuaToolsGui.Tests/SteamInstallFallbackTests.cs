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
}
