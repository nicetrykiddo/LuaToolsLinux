using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SteamlessFileSafetyTests
{
    [Fact]
    public void PatchedExecutableReplacesOriginalWithoutLosingOriginalBackup()
    {
        string root = Directory.CreateTempSubdirectory("luatools-atomic-exe-").FullName;
        try
        {
            string exe = Path.Combine(root, "Game.exe");
            string patched = exe + ".unpacked.exe";
            File.WriteAllText(exe, "original game executable");
            File.WriteAllText(patched, "validated replacement");
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite |
                    UnixFileMode.UserExecute);

            SteamlessService.CommitPatchedExecutable(exe, patched);
            Assert.Equal("validated replacement", File.ReadAllText(exe));
            Assert.Equal("original game executable", File.ReadAllText(exe + ".bak"));
            Assert.False(File.Exists(patched));
            if (OperatingSystem.IsLinux())
                Assert.True((File.GetUnixFileMode(exe) & UnixFileMode.UserExecute) != 0);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void InvalidReplacementNeverDeletesOriginal()
    {
        string root = Directory.CreateTempSubdirectory("luatools-bad-exe-").FullName;
        try
        {
            string exe = Path.Combine(root, "Game.exe");
            string patched = exe + ".unpacked.exe";
            File.WriteAllText(exe, "KEEP ORIGINAL");
            File.WriteAllText(patched, "");
            Assert.Throws<InvalidDataException>(() =>
                SteamlessService.CommitPatchedExecutable(exe, patched));
            Assert.Equal("KEEP ORIGINAL", File.ReadAllText(exe));
            Assert.False(File.Exists(exe + ".bak"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ExistingBackupIsNeverReplaced()
    {
        string root = Directory.CreateTempSubdirectory("luatools-backup-exe-").FullName;
        try
        {
            string exe = Path.Combine(root, "Game.exe");
            File.WriteAllText(exe, "original");
            File.WriteAllText(exe + ".bak", "known-good prior");
            File.WriteAllText(exe + ".unpacked.exe", "patched");
            SteamlessService.CommitPatchedExecutable(exe, exe + ".unpacked.exe");
            Assert.Equal("patched", File.ReadAllText(exe));
            Assert.Equal("known-good prior", File.ReadAllText(exe + ".bak"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
