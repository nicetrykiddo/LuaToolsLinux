using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SteamInstallFallbackTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("Steam acknowledged the installation.", false)]
    [InlineData("Steam's last recorded update mounted 0 game depots. Listed depot sizes are metadata.", true)]
    public void RedirectsOnlyKnownZeroDepotInstalls(string? report, bool expected)
    {
        Assert.Equal(expected, BuildsViewModel.ShouldOfferRawDepotDownload(report));
    }
}
