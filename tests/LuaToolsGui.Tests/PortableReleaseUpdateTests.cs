using LuaToolsGui.Services;
using System.Security.Cryptography;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class PortableReleaseUpdateTests
{
    [Theory]
    [InlineData("v1.1.4", 1, 1, 4)]
    [InlineData("v2.0.0-beta.1", 2, 0, 0)]
    public void ParsesTags(string tag, int major, int minor, int build)
    {
        var version = PortableReleaseUpdate.VersionFromTag(tag)!;
        Assert.Equal(major, version.Major);
        Assert.Equal(minor, version.Minor);
        Assert.Equal(build, version.Build);
    }

    [Fact]
    public void RejectsWrongArchiveHashOrFilename()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "fixture");
            string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            Assert.True(PortableReleaseUpdate.ChecksumMatches(
                hash + "  LuaToolsLinux-linux-x64-v1.1.4.tar.gz\n",
                "LuaToolsLinux-linux-x64-v1.1.4.tar.gz", path));
            Assert.False(PortableReleaseUpdate.ChecksumMatches(
                hash + "  wrong-file.tar.gz", "LuaToolsLinux-linux-x64-v1.1.4.tar.gz", path));
            Assert.False(PortableReleaseUpdate.ChecksumMatches(
                new string('0',64) + "  LuaToolsLinux-linux-x64-v1.1.4.tar.gz",
                "LuaToolsLinux-linux-x64-v1.1.4.tar.gz", path));
        }
        finally { File.Delete(path); }
    }
}
