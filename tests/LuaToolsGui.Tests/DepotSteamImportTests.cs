using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class DepotSteamImportTests
{
    [Fact]
    public void CompletedDownloadMovesGameFilesButPreservesDownloaderMetadata()
    {
        string root = Path.Combine(Path.GetTempPath(), "luatools-depot-import-" + Guid.NewGuid().ToString("N"));
        string source = Path.Combine(root, "download");
        string destination = Path.Combine(root, "SteamLibrary", "steamapps", "common", "Bodycam");
        try
        {
            Directory.CreateDirectory(Path.Combine(source, ".DepotDownloader"));
            Directory.CreateDirectory(Path.Combine(source, "Content", "Paks"));
            File.WriteAllText(Path.Combine(source, ".DepotDownloader", "manifest"), "state");
            File.WriteAllText(Path.Combine(source, "Content", "Paks", "pakchunk.bin"), "game");
            var imported = DepotSteamImport.MoveFiles(source, destination);
            Assert.Equal(1, imported.Moved);
            Assert.Equal(0, imported.Existing);
            Assert.Equal("game", File.ReadAllText(Path.Combine(destination, "Content", "Paks", "pakchunk.bin")));
            Assert.True(File.Exists(Path.Combine(source, ".DepotDownloader", "manifest")));
            Assert.False(File.Exists(Path.Combine(source, "Content", "Paks", "pakchunk.bin")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ExistingSteamFilesAreNeverOverwritten()
    {
        string root = Path.Combine(Path.GetTempPath(), "luatools-depot-import-" + Guid.NewGuid().ToString("N"));
        string source = Path.Combine(root, "download");
        string dest = Path.Combine(root, "steam");
        try
        {
            Directory.CreateDirectory(Path.Combine(source, ".DepotDownloader"));
            Directory.CreateDirectory(dest);
            File.WriteAllText(Path.Combine(source, "game.dat"), "download");
            File.WriteAllText(Path.Combine(dest, "game.dat"), "existing steam");
            var result = DepotSteamImport.MoveFiles(source, dest);
            Assert.Equal(0, result.Moved);
            Assert.Equal(1, result.Existing);
            Assert.Equal("existing steam", File.ReadAllText(Path.Combine(dest, "game.dat")));
            Assert.Equal("download", File.ReadAllText(Path.Combine(source, "game.dat")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ConflictsAreFoundBeforeAnyFileIsMoved()
    {
        string root = Path.Combine(Path.GetTempPath(), "luatools-depot-import-" + Guid.NewGuid().ToString("N"));
        string source = Path.Combine(root, "download");
        string dest = Path.Combine(root, "steam");
        try
        {
            Directory.CreateDirectory(Path.Combine(source, ".DepotDownloader"));
            Directory.CreateDirectory(dest);
            File.WriteAllText(Path.Combine(source, "good.dat"), "good");
            File.WriteAllText(Path.Combine(source, "conflict.dat"), "bad");
            Directory.CreateDirectory(Path.Combine(dest, "conflict.dat"));
            Assert.Throws<InvalidOperationException>(() => DepotSteamImport.MoveFiles(source, dest));
            Assert.True(File.Exists(Path.Combine(source, "good.dat")));
            Assert.False(File.Exists(Path.Combine(dest, "good.dat")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void RejectsUnmarkedAndNestedDownloads()
    {
        string root = Path.Combine(Path.GetTempPath(), "luatools-depot-import-" + Guid.NewGuid().ToString("N"));
        string source = Path.Combine(root, "download");
        try
        {
            Directory.CreateDirectory(source);
            Assert.Throws<InvalidOperationException>(() =>
                DepotSteamImport.MoveFiles(source, Path.Combine(root, "steam")));
            Directory.CreateDirectory(Path.Combine(source, ".DepotDownloader"));
            Assert.Throws<InvalidOperationException>(() =>
                DepotSteamImport.MoveFiles(source, Path.Combine(source, "steam")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}
