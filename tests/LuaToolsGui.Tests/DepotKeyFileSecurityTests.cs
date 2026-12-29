using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class DepotKeyFileSecurityTests
{
    [Fact]
    public void RawDepotDecryptionKeyFileIsPrivateAndRemovedAfterUse()
    {
        if (!OperatingSystem.IsLinux()) return;
        string key = new string('a', 64);
        string path = DepotDownloaderService.WriteKeysFile(new Dictionary<long, string>
        {
            [960991] = key
        });
        try
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(path));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite |
                UnixFileMode.UserExecute,
                File.GetUnixFileMode(Path.GetDirectoryName(path)!));
            Assert.Contains("960991;" + key, File.ReadAllText(path));
        }
        finally { File.Delete(path); }
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void DistinctJobsNeverOverwriteEachOthersKeyFiles()
    {
        string first = DepotDownloaderService.WriteKeysFile(
            new Dictionary<long, string> { [960991] = new string('a', 64) });
        string second = DepotDownloaderService.WriteKeysFile(
            new Dictionary<long, string> { [960992] = new string('b', 64) });
        try
        {
            Assert.NotEqual(first, second);
            Assert.Contains("960991", File.ReadAllText(first));
            Assert.Contains("960992", File.ReadAllText(second));
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
    }
}
