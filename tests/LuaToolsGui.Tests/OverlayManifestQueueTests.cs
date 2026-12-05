using LuaToolsGui.Services;
using LuaToolsGui.Services.Downloads;
using static LuaToolsGui.Services.StandaloneOverlay;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class OverlayManifestQueueTests
{
    [Fact]
    public async Task PauseWaitsForWorkerCancellationAndResumeUsesFreshManifestState()
    {
        var first = Game(1);
        var latest = first with { Depots = [first.Depots[1]] };
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumed = new TaskCompletionSource<GameState>(TaskCreationOptions.RunContinuationsAsynchronously);
        int attempts = 0;
        using var stopping = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await using var queue = new OverlayManifestQueue(async (game, ct) =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                using var signal = ct.Register(() => cancelled.TrySetResult());
                entered.TrySetResult();
                await release.Task.WaitAsync(stopping.Token);
                ct.ThrowIfCancellationRequested();
            }
            resumed.TrySetResult(game);
            return new JobResult(true, "Saved the remaining manifest.");
        }, stopping.Token);

        Assert.True(queue.Enqueue(first));
        queue.Advance([first], DateTimeOffset.UtcNow);
        try
        {
            await entered.Task.WaitAsync(stopping.Token);
            Assert.True(queue.Control(first.AppId, "pause-manifests"));
            await cancelled.Task.WaitAsync(stopping.Token);
            Assert.False(queue.Control(first.AppId, "resume-manifests"));
            Assert.Equal(OverlayManifestQueue.State.Pausing, queue.ForGame(first.AppId)?.Status);
        }
        finally { release.TrySetResult(); }

        await WaitForState(queue, latest, OverlayManifestQueue.State.Paused, stopping.Token);
        Assert.True(queue.Control(first.AppId, "resume-manifests"));
        queue.Advance([latest], DateTimeOffset.UtcNow);
        Assert.Equal(latest, await resumed.Task.WaitAsync(stopping.Token));
        await WaitForState(queue, latest, OverlayManifestQueue.State.Completed, stopping.Token);
    }

    [Fact]
    public async Task CancelAndRemoveRemainExplicitEvenWithAutomaticSync()
    {
        var game = Game(2);
        var now = DateTimeOffset.UtcNow;
        await using var queue = new OverlayManifestQueue(
            (_, _) => Task.FromResult(new JobResult(true, "Done")),
            CancellationToken.None);

        Assert.True(queue.Enqueue(game));
        Assert.False(queue.Enqueue(game));
        Assert.True(queue.Control(game.AppId, "cancel-manifests"));
        queue.Advance([game], now.AddMinutes(10));
        Assert.Equal(OverlayManifestQueue.State.Cancelled, queue.ForGame(game.AppId)?.Status);
        Assert.True(queue.Control(game.AppId, "remove-manifests"));
        queue.Advance([game], now.AddMinutes(20));
        Assert.Empty(queue.Snapshot());
        Assert.True(queue.Enqueue(game)); // explicit retry remains possible
    }

    private static GameState Game(long id) => new(id, "Fixture", true, $"{id}.lua", true,
        [new DepotState(101, "11", "11", "Pinned", "11", "Missing"),
         new DepotState(102, "22", "22", "Pinned", "22", "Missing")],
        [], "Installed", 0, 0);

    private static async Task WaitForState(
        OverlayManifestQueue queue, GameState game, OverlayManifestQueue.State expected, CancellationToken ct)
    {
        while (queue.ForGame(game.AppId)?.Status != expected)
        {
            await Task.Delay(10, ct);
            queue.Advance([game], DateTimeOffset.UtcNow);
        }
    }
}
