using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SteamSessionPreflightTests
{
    [Fact]
    public void RecognizesInjectedHookInProcessMemoryMaps()
    {
        const string maps =
            "7f0000-7f1000 r-xp 0000 00:01 100 /home/test/.local/share/SLSsteam/SLSsteam.so\n";
        Assert.True(SteamSessionPreflight.HasHook(maps));
    }

    [Theory]
    [InlineData("7f0000-7f1000 r-xp 0000 00:01 100 /usr/lib/steamclient.so\n")]
    [InlineData("7f0000-7f1000 r-xp 0000 00:01 100 /tmp/not-SLSsteam.so\n")]
    [InlineData("")]
    public void DoesNotMistakeOtherModulesForHook(string maps)
    {
        Assert.False(SteamSessionPreflight.HasHook(maps));
    }

    [Fact]
    public void UnhookedSteamRequiresAnExplicitUserRestart()
    {
        string? reason = SteamSessionPreflight.Explain(
            SteamSessionPreflight.HookState.Missing);
        Assert.NotNull(reason);
        Assert.Contains("Close Steam normally", reason);
        Assert.Null(SteamSessionPreflight.Explain(
            SteamSessionPreflight.HookState.Loaded));
        Assert.Null(SteamSessionPreflight.Explain(
            SteamSessionPreflight.HookState.Unknown));
    }
}
