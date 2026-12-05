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
}
