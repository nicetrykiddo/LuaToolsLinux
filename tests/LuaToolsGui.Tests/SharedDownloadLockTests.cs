using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SharedDownloadLockTests
{
    [Fact]
    public async Task DesktopWriteUsesSameLockAsOverlayOperation()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        const long appId = 426683;
        await using (await SharedDownloadLock.AcquireAppAsync(appId, timeout.Token))
        {
            Assert.Null(SharedDownloadLock.TryAcquireApp(appId));
            using var independent = SharedDownloadLock.TryAcquireApp(appId + 1);
            Assert.NotNull(independent);
        }
        using var desktop = SharedDownloadLock.TryAcquireApp(appId);
        Assert.NotNull(desktop);
        var waiting = SharedDownloadLock.AcquireAppAsync(appId, timeout.Token);
        Assert.False(waiting.IsCompleted);
        desktop.Dispose();
        await using var overlay = await waiting;
        Assert.True(overlay.CanWrite);
    }

    [Fact]
    public async Task SameGameWaitsUntilPreviousDownloadReleasesLock()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await using var first = await SharedDownloadLock.AcquireAppAsync(424242, timeout.Token);
        Task<FileStream> next = SharedDownloadLock.AcquireAppAsync(424242, timeout.Token);
        await Task.Delay(300, timeout.Token);
        Assert.False(next.IsCompleted);
        await first.DisposeAsync();
        await using var second = await next.WaitAsync(timeout.Token);
        Assert.True(second.CanWrite);
    }

    [Fact]
    public async Task DifferentGamesDoNotBlockOneAnother()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await using var first = await SharedDownloadLock.AcquireAppAsync(424242, timeout.Token);
        await using var second = await SharedDownloadLock.AcquireAppAsync(424243, timeout.Token);
        Assert.True(second.CanWrite);
    }

    [Fact]
    public async Task InstallWriteLockSerializesAndCanBeCancelled()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await using var first = await SharedDownloadLock.AcquireInstallAsync(timeout.Token);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SharedDownloadLock.AcquireInstallAsync(cancel.Token));
        await first.DisposeAsync();
        await using var second = await SharedDownloadLock.AcquireInstallAsync(timeout.Token);
        Assert.True(second.CanWrite);
    }
}
