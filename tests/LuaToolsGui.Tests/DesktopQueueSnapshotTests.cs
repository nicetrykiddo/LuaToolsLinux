using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;
public class DesktopQueueSnapshotTests
{
    [Fact]
    public void SnapshotIsAtomicRecentAndResilientToCorruption()
    {
        string dir = Path.Combine(Path.GetTempPath(), "lt-snapshot-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "desktop-queue.json");
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        try
        {
            DesktopQueueSnapshot.Write([
                new DesktopQueueSnapshot.Row(105600, "Terraria", "Depot", "Downloading", 50, 100, null)
            ], path, now);
            var item = Assert.Single(DesktopQueueSnapshot.Read(path, now + 500));
            Assert.Equal(105600, item.AppId);
            Assert.Equal(50, item.BytesRead);
            Assert.Empty(DesktopQueueSnapshot.Read(path, now + 16_000));
            Assert.Empty(DesktopQueueSnapshot.Read(path, now - 6_000));
            File.WriteAllText(path, "not json");
            Assert.Empty(DesktopQueueSnapshot.Read(path, now));
            DesktopQueueSnapshot.Delete(path);
            Assert.Empty(DesktopQueueSnapshot.Read(path, now));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
