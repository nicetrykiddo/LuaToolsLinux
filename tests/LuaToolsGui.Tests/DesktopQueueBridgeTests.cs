using LuaToolsGui.Services;
using LuaToolsGui.Services.Downloads;
using Xunit;

namespace LuaToolsGui.Tests;

public class DesktopQueueBridgeTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task FixRequestWaitsForItsOwnReceipt(int response)
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var result = (DesktopQueueBridge.FixDispatch)response;
            var wait = TimeSpan.FromSeconds(5);
            var first = DesktopQueueBridge.SendFixAsync(FixRequest(105600), CancellationToken.None, directory, wait);
            var second = DesktopQueueBridge.SendFixAsync(FixRequest(1888660), CancellationToken.None, directory, wait);
            var requests = DesktopQueueBridge.Receive(directory);
            Assert.Equal(2, requests.Length);
            Assert.NotEqual(requests[0].RequestId, requests[1].RequestId);

            DesktopQueueBridge.Reply(Assert.Single(requests, request => request.AppId == 1888660), result, directory);
            Assert.Equal(result, await second);
            Assert.False(first.IsCompleted);

            DesktopQueueBridge.Reply(Assert.Single(requests, request => request.AppId == 105600),
                DesktopQueueBridge.FixDispatch.Queued, directory);
            Assert.Equal(DesktopQueueBridge.FixDispatch.Queued, await first);
            Assert.Empty(Directory.EnumerateFiles(directory));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task MissingReceiptIsUnconfirmedAndLateRepliesDoNotLeaveFiles()
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var result = await DesktopQueueBridge.SendFixAsync(FixRequest(105600), CancellationToken.None,
                directory, timeout: TimeSpan.Zero);
            Assert.Equal(DesktopQueueBridge.FixDispatch.Unconfirmed, result);

            var request = Assert.Single(DesktopQueueBridge.Receive(directory));
            DesktopQueueBridge.Reply(request, DesktopQueueBridge.FixDispatch.Queued, directory);
            Assert.Empty(Directory.EnumerateFiles(directory));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void IdenticalFixIdsAreDistinctAcrossAppsAndSlots()
    {
        string key = ManifestJobFactory.DenuvoJobKey(105600, "fix-1", "fix");
        Assert.NotEqual(key, ManifestJobFactory.DenuvoJobKey(1888660, "fix-1", "fix"));
        Assert.NotEqual(key, ManifestJobFactory.DenuvoJobKey(105600, "fix-1", "manifest"));
    }

    private static DesktopQueueBridge.Command FixRequest(long appId) =>
        new("queue-fix", "", AppId: appId, FixId: "fix-1", Slot: "fix",
            GameName: "Fixture", FixTitle: "Patch", FileName: "patch.zip");

    [Fact]
    public void ValidatesCommandsRejectsReplaysAndConsumesOnce()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lt-ipc-" + Guid.NewGuid().ToString("N"));
        try
        {
            var command = new DesktopQueueBridge.Command("cancel", Guid.NewGuid().ToString("N"));
            Assert.True(DesktopQueueBridge.Send(command, dir));
            Assert.Equal(command.ItemId, Assert.Single(DesktopQueueBridge.Receive(dir)).ItemId);
            Assert.Empty(DesktopQueueBridge.Receive(dir));
            Assert.False(DesktopQueueBridge.Send(new("shell", command.ItemId), dir));
            Assert.False(DesktopQueueBridge.Send(new("cancel", "../outside"), dir));
            Assert.True(DesktopQueueBridge.Send(new DesktopQueueBridge.Command(
                "queue-fix", "", AppId: 105600, FixId: "fix-1", Slot: "fix",
                GameName: "Terraria", FixTitle: "Patch", FileName: "patch.zip"), dir));
            Assert.Equal("queue-fix", Assert.Single(DesktopQueueBridge.Receive(dir)).Operation);
            Assert.False(DesktopQueueBridge.Send(new DesktopQueueBridge.Command(
                "queue-fix", "", AppId: 105600, FixId: "fix-1", Slot: "fix",
                GameName: "Terraria", FixTitle: "Patch", FileName: "../escape.zip"), dir));
            Assert.True(DesktopQueueBridge.Send(command, dir));
            Assert.Empty(DesktopQueueBridge.Receive(dir,
                DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeMilliseconds()));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
