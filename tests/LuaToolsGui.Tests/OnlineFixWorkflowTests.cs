using System.IO.Compression;
using System.Net;
using System.Text;
using LuaToolsGui.Platform;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Downloads;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class OnlineFixWorkflowTests
{
    private const long AppId = 2_049_711_417;
    private const string FixId = "online-fix:heron-17";
    private const string FixtureToken = "sundial-84";

    [Fact]
    public async Task SignedArchiveAppliesAndRevertsThroughTheSharedJob()
    {
        var root = Directory.CreateTempSubdirectory();
        string? stagedPath = null;
        try
        {
            string steamApps = Path.Combine(root.FullName, "steamapps");
            string game = Directory.CreateDirectory(Path.Combine(steamApps, "common", "Fixture")).FullName;
            File.WriteAllText(Path.Combine(steamApps, $"appmanifest_{AppId}.acf"),
                $$""" "AppState" { "appid" "{{AppId}}" "name" "Fixture" "installdir" "Fixture" } """);

            string original = Path.Combine(game, "data.txt");
            string added = Path.Combine(game, "new.txt");
            string unrelated = Path.Combine(game, "unchanged.txt");
            File.WriteAllBytes(original, [0xCD, 0x0D, 0x0A, 0x00]);
            File.WriteAllText(unrelated, "unrelated data");

            using var handler = new FixServer(CreateArchive());
            using var http = new HttpClient(handler) { BaseAddress = new Uri("https://heron.test") };
            var covers = new CoverCache();
            var api = new LuaToolsApiClient(http, () => Task.FromResult(FixtureToken), null!, covers);
            var settings = new SettingsService(root.FullName) { SteamPathOverride = root.FullName };
            var steam = new SteamService(settings, new LinuxPlatformService());
            var library = new SteamLibraryService(steam);
            var index = new AppliedFixIndexService(library, NullLogger<AppliedFixIndexService>.Instance)
                { FilePath = Path.Combine(root.FullName, "fix-index.json") };
            var jobs = new ManifestJobFactory(api, null!, settings, null!, library, steam, covers,
                new ToastService(), null!, null!, null!, index);

            var job = jobs.CreateDenuvoJob(FixId, "fix", "heron.zip", AppId, "Fixture", "Heron update");
            Assert.Equal(DownloadKind.DenuvoFix, job.Kind);
            var item = new DownloadItem(job);

            var download = await job.DownloadAsync(item, new Progress<DownloadProgress>(), CancellationToken.None);
            stagedPath = download.FilePath;
            Assert.True(File.Exists(stagedPath));
            Assert.Equal(2, handler.RequestCount);
            Assert.Equal(new byte[] { 0xCD, 0x0D, 0x0A, 0x00 }, File.ReadAllBytes(original));

            var applied = await job.InstallAsync(download, item, CancellationToken.None);
            Assert.True(applied.Ok, applied.Message);
            Assert.False(File.Exists(stagedPath));
            Assert.Equal("patched data", File.ReadAllText(original));
            Assert.Equal("new data", File.ReadAllText(added));
            string recordPath = ManifestJobFactory.GetFixRecordPath(game, FixId);
            var record = Assert.IsType<Models.DenuvoFixRecord>(ManifestJobFactory.ReadFixRecord(recordPath));
            Assert.Equal(AppId, record.AppId);
            Assert.Equal(FixId, record.FixId);
            Assert.Equal(2, record.Files.Count);
            var appliedEntry = Assert.Single(await index.ListAsync());
            Assert.Equal(FixId, appliedEntry.FixId);
            Assert.Equal(2, appliedEntry.FileCount);
            string backupPath = Path.Combine(game, ManifestJobFactory.FixRecordDir,
                Assert.Single(record.Files, file => file.Action == "modified").BackupPath!);
            Assert.Equal(new byte[] { 0xCD, 0x0D, 0x0A, 0x00 }, File.ReadAllBytes(backupPath));

            var restored = jobs.RevertDenuvoFix(AppId, FixId, "Fixture");
            Assert.True(restored.Ok, restored.Message);
            Assert.False(File.Exists(added));
            Assert.False(File.Exists(recordPath));
            Assert.False(File.Exists(backupPath));
            Assert.DoesNotContain(FixId, File.ReadAllText(index.FilePath));
            Assert.Equal(new byte[] { 0xCD, 0x0D, 0x0A, 0x00 }, File.ReadAllBytes(original));
            Assert.Equal("unrelated data", File.ReadAllText(unrelated));
        }
        finally
        {
            if (stagedPath is not null) File.Delete(stagedPath);
            root.Delete(recursive: true);
        }
    }

    private static byte[] CreateArchive()
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var data = new StreamWriter(archive.CreateEntry("data.txt").Open()))
                data.Write("patched data");
            using (var data = new StreamWriter(archive.CreateEntry("new.txt").Open()))
                data.Write("new data");
        }
        return output.ToArray();
    }

    private sealed class FixServer(byte[] archive) : HttpMessageHandler
    {
        internal int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            RequestCount++;
            Assert.Equal(HttpMethod.Get, request.Method);
            if (RequestCount == 1)
            {
                Assert.Equal($"https://heron.test/api/denuvo/download?fix={Uri.EscapeDataString(FixId)}&slot=fix",
                    request.RequestUri!.AbsoluteUri);
                Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
                Assert.Equal(FixtureToken, request.Headers.Authorization?.Parameter);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"url":"https://sundial.test/heron.zip"}""",
                        Encoding.UTF8, "application/json")
                });
            }

            Assert.Equal(2, RequestCount);
            Assert.Equal("https://sundial.test/heron.zip", request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(archive)
            });
        }
    }
}
