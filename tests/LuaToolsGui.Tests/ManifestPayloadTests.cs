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

    [Fact]
    public void ManifestOnlyBundleReportsSuccessWithoutClaimingALuaWasImported()
    {
        string root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            const long app = 1148350;
            string steamRoot = Path.Combine(root, "steam");
            Directory.CreateDirectory(steamRoot);
            var settings = new SettingsService(root) { SteamPathOverride = steamRoot };
            var steam = new SteamService(settings, new LinuxPlatformService());
            var vault = new LuaVault(() => steam.StPlugInDir, Path.Combine(root, "vault"));
            var installer = new LuaInstaller(steam, settings, new CacheService(root), vault);
            string path = Path.Combine(root, "bundle.zip");
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            using (var contents = archive.CreateEntry("101_999.manifest").Open())
            {
                // Empty payload plus metadata describing depot 101 and manifest 999.
                contents.Write([0xD0, 0x17, 0xF6, 0x71, 0, 0, 0, 0,
                    0xBE, 0x12, 0x48, 0x1F, 5, 0, 0, 0, 8, 101, 16, 0xE7, 0x07]);
            }

            var result = ManifestImportPipeline.Import(installer, new DownloadedFile(path, "bundle.zip"), app,
                allowOverwrite: false);
            var outcome = ManifestImportPipeline.Describe(result);

            Assert.True(outcome.Ok);
            Assert.StartsWith("Imported 1 depot manifest.", outcome.Message);
            Assert.Null(installer.ReadInstalledLua(app));
            Assert.True(File.Exists(Path.Combine(steamRoot, "depotcache", "101_999.manifest")));
        }
        finally { Directory.Delete(root, recursive: true); }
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
            string installed = Path.Combine(steamRoot, "config", "stplug-in", "2406770.lua");
            Assert.Equal(success, File.Exists(installed));
            if (success && OperatingSystem.IsLinux())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    File.GetUnixFileMode(installed));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
