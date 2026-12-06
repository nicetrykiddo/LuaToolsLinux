using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SteamSessionLifetimeTests
{
    [Fact]
    public async Task RunningSteamStartsWithoutDelay()
    {
        Assert.True(await SteamSessionLifetime.WaitForStartAsync(() => true,
            TimeSpan.Zero, CancellationToken.None));
    }

    [Fact]
    public async Task StalePidEventCannotKeepAnIdleOverlayRunning()
    {
        Assert.False(await SteamSessionLifetime.WaitForStartAsync(() => false,
            TimeSpan.Zero, CancellationToken.None));
    }

    [Fact]
    public async Task CancelledStartupDoesNotStartTheOverlay()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.False(await SteamSessionLifetime.WaitForStartAsync(() => true,
            TimeSpan.Zero, stop.Token));
    }

    [Fact]
    public void ShortClientReexecDoesNotEndTheSession()
    {
        var grace = TimeSpan.FromSeconds(10);
        Assert.False(SteamSessionLifetime.HasExpired(null, grace));
        Assert.False(SteamSessionLifetime.HasExpired(TimeSpan.FromSeconds(9), grace));
        Assert.True(SteamSessionLifetime.HasExpired(grace, grace));
    }
}
