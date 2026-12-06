using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SteamLaunchTests
{
    [Fact]
    public void NativeLaunchUsesSlssteamWithoutExternalInstaller()
    {
        const string sls = "/home/test/.local/share/SLSsteam/path/steam";
        var launch = SteamService.BuildNativeLauncher(sls);
        Assert.Equal(sls, launch.FileName);
        Assert.Equal(new[] { "-cef-enable-debugging" }, launch.ArgumentList);
        Assert.False(launch.UseShellExecute);
        Assert.True(launch.CreateNoWindow);
    }
}
