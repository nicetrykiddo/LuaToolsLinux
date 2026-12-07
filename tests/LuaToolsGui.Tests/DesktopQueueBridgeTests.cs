using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public class DesktopQueueBridgeTests
{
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
