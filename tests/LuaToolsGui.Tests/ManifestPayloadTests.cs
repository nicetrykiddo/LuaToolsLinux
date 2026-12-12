using System.IO.Compression;
using LuaToolsGui.Platform;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Downloads;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class ManifestPayloadTests
{
    [Fact]
    public void ZipBytesAreRecognizedEvenWhenProviderNamesFileLua()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".lua");
        try
        {
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using var writer = new StreamWriter(archive.CreateEntry("2406770.lua").Open());
                writer.Write("addappid(2406770)");
            }
            Assert.True(ManifestJobFactory.IsZip(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void BareLuaIsNotTreatedAsZipBecauseOfFilename()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".zip");
        try
        {
            File.WriteAllText(path, "addappid(2406770)");
            Assert.False(ManifestJobFactory.IsZip(path));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("2406770.zip", "addappid(2406770)", true)]
    [InlineData("100.lua", "addappid(2406770)", false)]
    [InlineData("2406770.lua", "addappid(100)", false)]
    public void StagedBareLuaUsesOriginalFileIdentity(string downloadName, string body, bool success)
    {
        string root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string steamRoot = Path.Combine(root, "steam");
            Directory.CreateDirectory(Path.Combine(steamRoot, "steamapps"));
            File.WriteAllText(Path.Combine(steamRoot, "steam.sh"), "");
            var settings = new SettingsService(root) { SteamPathOverride = steamRoot };
            var steam = new SteamService(settings, new LinuxPlatformService());
            var vault = new LuaVault(() => steam.StPlugInDir, Path.Combine(root, "vault"));
            var installer = new LuaInstaller(steam, settings, new CacheService(root), vault);

            string staged = Path.Combine(root, $"123abc456-{downloadName}");
            File.WriteAllText(staged, body);

            var result = ManifestImportPipeline.Import(
                installer, new DownloadedFile(staged, downloadName), 2406770, allowOverwrite: false);

            Assert.Equal(success, result.LuaInstalled);
            Assert.Equal(success, File.Exists(Path.Combine(steamRoot, "config", "stplug-in", "2406770.lua")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
