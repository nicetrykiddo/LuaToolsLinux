using System.IO.Compression;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class LocalSaveBackupTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory().FullName;
    public void Dispose() => Directory.Delete(root, true);

    private string Put(string path)
    {
        string file = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "original");
        return file;
    }

    [Fact]
    public async Task BackupIncludesTerrariaAndOneSteamProfileWithoutFollowingLinks()
    {
        var player = Put("Terraria/Players/local.plr");
        Put("Terraria/Worlds/world.wld");
        Put("userdata/45/105600/remote/cloud.dat");
        Put("userdata/45/480/remote/unrelated");
        File.CreateSymbolicLink(player + ".link", Put("other/private"));
        Directory.CreateSymbolicLink(player + ".dir", Path.Combine(root,"other"));
        var backup = new LocalSaveBackup(root,root);
        using var zip = ZipFile.OpenRead(await backup.WriteAsync(105600, default));
        Assert.Equal(new[] {"Steam/remote/cloud.dat","Terraria/Players/local.plr","Terraria/Worlds/world.wld"},
            zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        Assert.Equal("original", File.ReadAllText(player));
        Put("userdata/46/480/remote/unrelated");
        await Assert.ThrowsAsync<FileNotFoundException>(() => backup.WriteAsync(480,default));
    }

    [Fact]
    public async Task DeniedUploadIsHandledOnceAndManualArchivesSurviveRotation()
    {
        var now = DateTime.Now.AddMinutes(-2);
        Put("userdata/45/480/remote/cloud.dat");
        var backup = new LocalSaveBackup(root,root);
        var manual = await backup.WriteAsync(480,default);
        var log = Put("logs/cloud_log.txt");
        File.WriteAllText(log,$"[{now:yyyy-MM-dd HH:mm:ss}] [AppID 480] Upload complete, result Access Denied\r\n");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var watch = backup.WatchAsync(stop.Token);
        string dir = Path.GetDirectoryName(manual)!;
        while (!Directory.EnumerateFiles(dir,"auto-*.zip").Any()) await Task.Delay(10,stop.Token);
        stop.Cancel();
        await watch;
        var initial = Directory.GetFiles(dir,"auto-*.zip").Single();
        Assert.Equal(initial, await backup.WriteAsync(480,default,now));
        for (int i=1; i<=5; i++) await backup.WriteAsync(480,default,now.AddSeconds(i));
        Assert.False(File.Exists(initial));
        Assert.True(File.Exists(manual));
        Assert.Equal(5,Directory.GetFiles(dir,"auto-*.zip").Length);
    }

    [Fact]
    public void LatestResultWinsAndExpiredEventsAreIgnored()
    {
        var now = new DateTime(2026,12,27,1,0,0);
        var result = LocalSaveBackup.Denied("""
            [2026-12-25 15:00:00] [AppID 480] Upload complete, result Access Denied
            [2026-12-27 00:00:00] [AppID 105600] Upload complete, result Access Denied
            [2026-12-27 00:01:00] [AppID 105600] Upload complete, result OK
            [2026-12-27 00:01:00] [AppID 7] Upload Access Denied for file example
            """,now);
        Assert.Empty(result);
    }
}
