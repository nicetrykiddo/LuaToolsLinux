using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SlsUserModuleSyncTests
{
    [Fact]
    public void ReplacesStaleModuleAndBacksUpOriginal()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var paths = new TestPaths();
        File.WriteAllText(paths.Packaged, "new-module");
        File.WriteAllText(paths.Legacy, "old-module");
        string? backup = SlsUserModuleSync.SyncExisting(paths.Packaged, paths.Legacy);
        Assert.NotNull(backup);
        Assert.NotEmpty(backup);
        Assert.Equal("old-module", File.ReadAllText(backup!));
        Assert.Equal("new-module", File.ReadAllText(paths.Legacy));
        Assert.Equal("", SlsUserModuleSync.SyncExisting(paths.Packaged, paths.Legacy));
    }

    [Fact]
    public void DoesNotCreateLegacyModuleIfNoStandaloneInstallExists()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var paths = new TestPaths();
        File.WriteAllText(paths.Packaged, "new-module");
        Assert.Null(SlsUserModuleSync.SyncExisting(paths.Packaged, paths.Legacy));
        Assert.False(File.Exists(paths.Legacy));
    }

    [Fact]
    public void ReplacesRuntimeBreakingSymlinkWithRealFile()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var paths = new TestPaths();
        File.WriteAllText(paths.Packaged, "new-module");
        File.CreateSymbolicLink(paths.Legacy, paths.Packaged);
        string? backup = SlsUserModuleSync.SyncExisting(paths.Packaged, paths.Legacy);
        Assert.NotNull(backup);
        Assert.False(new FileInfo(paths.Legacy).LinkTarget is not null);
        Assert.Equal("new-module", File.ReadAllText(paths.Legacy));
        Assert.Equal(paths.Packaged, new FileInfo(backup!).LinkTarget);
    }

    [Fact]
    public void DoesNotModifyFilesWithinSymlinkedModuleDirectory()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var paths = new TestPaths();
        File.WriteAllText(paths.Packaged, "new-module");
        string real = Path.Combine(paths.Root, "real");
        string link = Path.Combine(paths.Root, "link");
        Directory.CreateDirectory(real);
        File.CreateSymbolicLink(link, real);
        string original = Path.Combine(real, "SLSsteam.so");
        File.WriteAllText(original, "old-module");
        Assert.Throws<IOException>(() =>
            SlsUserModuleSync.SyncExisting(paths.Packaged, Path.Combine(link, "SLSsteam.so")));
        Assert.Equal("old-module", File.ReadAllText(original));
    }

    private sealed class TestPaths : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("luatools-sls-sync-").FullName;
        public string Packaged => Path.Combine(Root, "packaged.so");
        public string Legacy => Path.Combine(Root, "SLSsteam.so");
        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
