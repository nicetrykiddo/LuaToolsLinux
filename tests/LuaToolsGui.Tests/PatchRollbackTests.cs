using System.IO.Compression;
using LuaToolsGui.Platform;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Downloads;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class PatchRollbackTests
{
    [Fact]
    public void PatchAndRollbackPreserveTheGameWhenABackupIsDamaged()
    {
        string root = Directory.CreateTempSubdirectory("luatools-patch-").FullName;
        try
        {
            string steamRoot = Path.Combine(root, "steam");
            string steamApps = Path.Combine(steamRoot, "steamapps");
            string game = Directory.CreateDirectory(Path.Combine(steamApps, "common", "Fixture")).FullName;
            File.WriteAllText(Path.Combine(steamApps, "appmanifest_100.acf"),
                """ "AppState" { "appid" "100" "name" "Fixture" "installdir" "Fixture" } """);

            var settings = new SettingsService(root) { SteamPathOverride = steamRoot };
            var steam = new SteamService(settings, new LinuxPlatformService());
            var library = new SteamLibraryService(steam);
            var index = new AppliedFixIndexService(library, NullLogger<AppliedFixIndexService>.Instance)
                { FilePath = Path.Combine(root, "fix-index.json") };
            var jobs = new ManifestJobFactory(null!, null!, settings, null!, library, steam, null!,
                new ToastService(), null!, null!, null!, index);
            string original = Path.Combine(game, "data.txt");
            string added = Path.Combine(game, "new.txt");
            File.WriteAllText(original, "original data");
            string zipPath = Path.Combine(root, "patch.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                using (var file = new StreamWriter(zip.CreateEntry("data.txt").Open()))
                    file.Write("patched data");
                using (var file = new StreamWriter(zip.CreateEntry("new.txt").Open()))
                    file.Write("new data");
            }

            const string fixId = "fixture";
            var result = jobs.ApplyDenuvoFix(new DownloadedFile(zipPath, "patch.zip"), 100, fixId, "Fixture");
            Assert.True(result.Ok, result.Message);
            Assert.Equal("patched data", File.ReadAllText(original));
            Assert.Equal("new data", File.ReadAllText(added));

            string recordPath = ManifestJobFactory.GetFixRecordPath(game, fixId);
            var record = Assert.IsType<LuaToolsGui.Models.DenuvoFixRecord>(ManifestJobFactory.ReadFixRecord(recordPath));
            var entry = Assert.Single(record.Files, item => item.Action == "modified");
            string backup = Path.Combine(game, ManifestJobFactory.FixRecordDir, entry.BackupPath!);
            Assert.Equal("original data", File.ReadAllText(backup));
            File.WriteAllText(backup, "damaged backup");

            Assert.False(jobs.RevertDenuvoFix(100, fixId, "Fixture").Ok);
            Assert.Equal("patched data", File.ReadAllText(original));
            Assert.True(File.Exists(recordPath));

            File.WriteAllText(backup, "original data");
            Assert.True(ManifestJobFactory.RevertRecordedFix(library, index, 100, fixId, "Fixture").Ok);
            Assert.Equal("original data", File.ReadAllText(original));
            Assert.False(File.Exists(added));
            Assert.False(File.Exists(recordPath));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void PatchCanBeRetriedWhenEveryDestinationWriteFailed()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string steamApps = Path.Combine(root.FullName, "steamapps");
            string game = Directory.CreateDirectory(Path.Combine(steamApps, "common", "Fixture")).FullName;
            File.WriteAllText(Path.Combine(steamApps, "appmanifest_100.acf"),
                """ "AppState" { "appid" "100" "name" "Fixture" "installdir" "Fixture" } """);

            var settings = new SettingsService(root.FullName) { SteamPathOverride = root.FullName };
            var steam = new SteamService(settings, new LinuxPlatformService());
            var library = new SteamLibraryService(steam);
            var index = new AppliedFixIndexService(library, NullLogger<AppliedFixIndexService>.Instance)
                { FilePath = Path.Combine(root.FullName, "fix-index.json") };
            var jobs = new ManifestJobFactory(null!, null!, settings, null!, library, steam, null!,
                new ToastService(), null!, null!, null!, index);

            const string fixId = "stencil-42";
            string destination = Directory.CreateDirectory(Path.Combine(game, "data.txt")).FullName;
            string recordPath = ManifestJobFactory.GetFixRecordPath(game, fixId);
            string zipPath = Path.Combine(root.FullName, "stencil.zip");

            Assert.False(jobs.ApplyDenuvoFix(PrepareArchive(), 100, fixId, "Fixture").Ok);
            Assert.True(Directory.Exists(destination));
            Assert.False(File.Exists(recordPath));
            Assert.False(File.Exists(index.FilePath));

            Directory.Delete(destination);

            var retried = jobs.ApplyDenuvoFix(PrepareArchive(), 100, fixId, "Fixture");
            Assert.True(retried.Ok, retried.Message);
            Assert.Equal("patched data", File.ReadAllText(destination));
            Assert.True(File.Exists(recordPath));

            DownloadedFile PrepareArchive()
            {
                using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
                using var entry = new StreamWriter(zip.CreateEntry("data.txt").Open());
                entry.Write("patched data");
                return new DownloadedFile(zipPath, "stencil.zip");
            }
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void PatchFilesCannotResolveThroughSymlinks()
    {
        if (!OperatingSystem.IsLinux()) return;
        string root = Directory.CreateTempSubdirectory("luatools-patch-path-").FullName;
        try
        {
            string game = Directory.CreateDirectory(Path.Combine(root, "game")).FullName;
            string other = Directory.CreateDirectory(Path.Combine(root, "other")).FullName;
            Directory.CreateSymbolicLink(Path.Combine(game, "data"), other);
            Assert.Null(ManifestJobFactory.ResolveInside(game, "data/file.txt"));
            Assert.Equal(Path.Combine(game, "scenes", "file.txt"),
                ManifestJobFactory.ResolveInside(game, "scenes/file.txt"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
