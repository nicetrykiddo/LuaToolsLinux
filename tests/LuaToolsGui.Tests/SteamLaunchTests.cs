using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SteamLaunchTests
{
    [Fact]
    public void NativeLaunchUsesConfiguredHookAwareWrapper()
    {
        var info = SteamService.BuildNativeLauncher(
            "/home/test/.local/bin/stm", "/home/test/.local/share/SLSsteam/path/steam");

        Assert.Equal("/home/test/.local/bin/stm", info.FileName);
        Assert.Equal(new[] { "launch", "-cef-enable-debugging" }, info.ArgumentList);
        Assert.False(info.UseShellExecute);
        Assert.True(info.CreateNoWindow);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void NativeLaunchFallsBackToExistingSlsWrapperWithoutStm(string? missing)
    {
        const string sls = "/home/test/.local/share/SLSsteam/path/steam";
        var info = SteamService.BuildNativeLauncher(missing, sls);

        Assert.Equal(sls, info.FileName);
        Assert.Equal(new[] { "-cef-enable-debugging" }, info.ArgumentList);
    }
}
