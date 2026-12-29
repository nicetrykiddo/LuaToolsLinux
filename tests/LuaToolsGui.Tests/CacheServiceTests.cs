using LuaToolsGui.Services;
using LuaToolsGui.Services.Downloads;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class CacheServiceTests : IDisposable
{
    private readonly string _path = Directory.CreateTempSubdirectory().FullName;

    [Fact]
    public async Task IndependentUpdatesSurviveConcurrentWriters()
    {
        var desktop = new CacheService(_path);
        var overlay = new CacheService(_path);

        await Task.WhenAll(
            Task.Run(() => desktop.OnboardingComplete = true),
            Task.Run(() => overlay.DepotDownloaderVersion = "v1"));

        Assert.True(overlay.OnboardingComplete);
        Assert.Equal("v1", desktop.DepotDownloaderVersion);
    }

    [Fact]
    public void HistoryAndNotificationsApplyChangesToTheCurrentFile()
    {
        var desktop = new CacheService(_path);
        var overlay = new CacheService(_path);
        desktop.RecordLoadedAppId(10);
        overlay.RecordLoadedAppId(20);
        desktop.RemoveLoadedAppId(10);

        desktop.RecordDownloadHistory([MakeRecord("first", 10)]);
        overlay.RecordDownloadHistory([MakeRecord("second", 20)]);
        desktop.RemoveDownloadHistory("first");

        Assert.Equal([20L], overlay.GetLoadedAppIds());
        Assert.Equal("second", Assert.Single(desktop.GetDownloadHistory()).Id);
    }

    [Fact]
    public void CacheWriteIsAtomicAndPrivateOnLinux()
    {
        if (!OperatingSystem.IsLinux()) return;
        var cache = new CacheService(_path);
        cache.RecordLoadedAppId(960990);
        string file = Path.Combine(_path, "LuaToolsGui", "cache.json");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite,
            File.GetUnixFileMode(file));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(file)!, "*.tmp"));
        Assert.Equal([960990L], new CacheService(_path).GetLoadedAppIds());
    }

    private static DownloadHistoryRecord MakeRecord(string id, long time) =>
        new(id, "Manifest", 10, "Test game", "", 100, "Completed", null, time);

    public void Dispose() => Directory.Delete(_path, recursive: true);
}
