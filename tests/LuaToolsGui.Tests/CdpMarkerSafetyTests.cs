using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class CdpMarkerSafetyTests
{
    [Fact]
    public void UnownedSteamMarkerDirectoryWithFilesIsNeverDeleteable()
    {
        string root = Directory.CreateTempSubdirectory("luatools-marker-safety-").FullName;
        try
        {
            string marker = Path.Combine(root, ".cef-enable-remote-debugging");
            Directory.CreateDirectory(marker);
            Assert.True(PluginInstallerService.IsSafeToReplaceCdpMarker(marker));
            string userFile = Path.Combine(marker, "my-settings.txt");
            File.WriteAllText(userFile, "KEEP THIS");
            Assert.False(PluginInstallerService.IsSafeToReplaceCdpMarker(marker));
            Assert.Equal("KEEP THIS", File.ReadAllText(userFile));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void UnownedNonEmptyMarkerFileIsPreserved()
    {
        string root = Directory.CreateTempSubdirectory("luatools-marker-file-").FullName;
        try
        {
            string marker = Path.Combine(root, ".cef-enable-remote-debugging");
            File.WriteAllText(marker, "third-party marker");
            Assert.False(PluginInstallerService.IsSafeToReplaceCdpMarker(marker));
            Assert.True(File.Exists(marker));
            File.WriteAllText(marker, "");
            Assert.True(PluginInstallerService.IsSafeToReplaceCdpMarker(marker));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void CmdShellMetacharactersCannotAppearInMarkerPaths()
    {
        string root = Path.GetFullPath(Path.GetTempPath());
        Assert.True(PluginInstallerService.IsSafeCdpMarkerCommandPath(
            Path.Combine(root, "Steam", ".cef-enable-remote-debugging")));
        foreach (string character in new[] { "&", "|", "^", "%", "!", "\"" })
            Assert.False(PluginInstallerService.IsSafeCdpMarkerCommandPath(
                Path.Combine(root, "Steam" + character + "bad", ".cef-enable-remote-debugging")));
    }
}
