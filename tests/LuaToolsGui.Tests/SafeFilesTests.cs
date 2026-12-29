using System.Text;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SafeFilesTests
{
    [Fact]
    public void SafeReplacementKeepsDepotKeysPrivate()
    {
        if (!OperatingSystem.IsLinux()) return;
        string root = Directory.CreateTempSubdirectory("luatools-file-permissions-").FullName;
        try
        {
            string destination = Path.Combine(root, "960990.lua");
            File.WriteAllText(destination, "previous");
            File.SetUnixFileMode(destination, UnixFileMode.UserRead | UnixFileMode.UserWrite |
                UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            using var source = new MemoryStream(Encoding.UTF8.GetBytes("addappid(960990)"));
            SafeFiles.WriteReplace(source, destination, 16_384);
            Assert.Equal("addappid(960990)", File.ReadAllText(destination));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(destination));
            Assert.Single(Directory.EnumerateFiles(root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void OversizeReplacementPreservesPreviousFile()
    {
        string root = Directory.CreateTempSubdirectory("luatools-file-size-").FullName;
        try
        {
            string path = Path.Combine(root, "game.lua");
            File.WriteAllText(path, "original");
            using var bytes = new MemoryStream(new byte[1025]);
            Assert.Throws<InvalidDataException>(() => SafeFiles.WriteReplace(bytes, path, 1024));
            Assert.Equal("original", File.ReadAllText(path));
            Assert.Single(Directory.EnumerateFiles(root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
