using LuaToolsGui.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class LegacyInjectorTests
{
    [Fact]
    public async Task LinuxDesktopNeverStartsOldStorePopupInjector()
    {
        if (!OperatingSystem.IsLinux()) return;
        var injector = new CefInjectorService(NullLogger<CefInjectorService>.Instance);
        await injector.StartAsync(CancellationToken.None);
        Assert.False(injector.LegacyStoreLoopStarted);
        await injector.StopAsync(CancellationToken.None);
    }
    [Theory]
    [InlineData("https://store.steampowered.com/app/960990/", true)]
    [InlineData("https://store.steampowered.com/", true)]
    [InlineData("http://store.steampowered.com/app/960990/", false)]
    [InlineData("https://store.steampowered.com.evil.example/", false)]
    [InlineData("https://evil.example/?next=store.steampowered.com", false)]
    [InlineData("https://evil.example/store.steampowered.com", false)]
    [InlineData("https://store.steampowered.com@evil.example/", false)]
    [InlineData("file:///store.steampowered.com", false)]
    [InlineData(null, false)]
    public void LegacyInjectorNeverInjectsIntoForgedStoreUrls(string? url, bool allowed)
    {
        Assert.Equal(allowed, CefInjectorService.IsTrustedStoreTab(url));
    }

    [Theory]
    [InlineData("ws://127.0.0.1:8080/devtools/page/ABC", true)]
    [InlineData("ws://localhost:9222/devtools/page/ABC", true)]
    [InlineData("ws://evil.example:8080/devtools/page/ABC", false)]
    [InlineData("wss://127.0.0.1:8080/devtools/page/ABC", false)]
    [InlineData("ws://127.0.0.1:8080/devtools/browser/ABC", false)]
    [InlineData("ws://127.0.0.1.evil.example:8080/devtools/page/ABC", false)]
    [InlineData(null, false)]
    public void LegacyInjectorOnlyUsesLocalSteamPageWebSockets(string? endpoint, bool allowed)
    {
        Assert.Equal(allowed, CefInjectorService.IsLocalCdpSocket(endpoint));
    }

}
