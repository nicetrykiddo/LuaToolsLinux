using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SteamNativeContentDiagnosisTests
{
    [Fact]
    public void WindowsOnlyTitleExplainsProtonRequirementWithoutClaimingEntitlement()
    {
        var info = new AppDepotInfo(960990,
            [new ContentDepot(960991, 46_331_916_288, null, false, "windows", null, "1913757105463724521")],
            [], []);
        string hint = Assert.IsType<string>(LinuxDoctor.ContentPlatformHint(info));
        Assert.Contains("Proton", hint);
        Assert.Contains("account-entitlement", hint);
    }

    [Fact]
    public void MultiplatformGameDoesNotForceProton()
    {
        var info = new AppDepotInfo(100,
            [new ContentDepot(101, 1000, null, false, "windows", null),
             new ContentDepot(102, 1000, null, false, "linux", null)],
            [], []);
        Assert.Null(LinuxDoctor.ContentPlatformHint(info));
    }

    [Fact]
    public void UnknownOsCannotBeMistakenForWindowsOnly()
    {
        var info = new AppDepotInfo(100,
            [new ContentDepot(101, 1000, null, false, "windows", null),
             new ContentDepot(102, 1000, null, false, null, null)],
            [], []);
        Assert.Null(LinuxDoctor.ContentPlatformHint(info));
    }
}
