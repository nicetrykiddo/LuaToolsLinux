using System.Net.Http;
using System.Net.Http.Headers;
using LuaToolsGui.Services.Downloads;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class HttpFileDownloaderRegressionTests
{
    [Fact]
    public async Task TwoSameNamedDownloadsHaveDifferentStagingFiles()
    {
        using var first = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([1, 2, 3])
        };
        using var second = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([9, 8, 7])
        };
        first.Content.Headers.ContentDisposition =
            new ContentDispositionHeaderValue("attachment") { FileName = "fix.zip" };
        second.Content.Headers.ContentDisposition =
            new ContentDispositionHeaderValue("attachment") { FileName = "fix.zip" };
        var a = await HttpFileDownloader.SaveResponseAsync(
            first, "fix.zip", null, CancellationToken.None);
        var b = await HttpFileDownloader.SaveResponseAsync(
            second, "fix.zip", null, CancellationToken.None);
        try
        {
            Assert.Equal("fix.zip", a.FileName);
            Assert.Equal("fix.zip", b.FileName);
            Assert.NotEqual(a.FilePath, b.FilePath);
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(a.FilePath));
            Assert.Equal(new byte[] { 9, 8, 7 }, File.ReadAllBytes(b.FilePath));
        }
        finally { File.Delete(a.FilePath); File.Delete(b.FilePath); }
    }

    [Fact]
    public async Task UnsafeServerNameNeverEscapesStagingDirectory()
    {
        using var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([1])
        };
        response.Content.Headers.ContentDisposition =
            new ContentDispositionHeaderValue("attachment") { FileName = "../outside.lua" };
        var downloaded = await HttpFileDownloader.SaveResponseAsync(
            response, "backup.lua", null, CancellationToken.None);
        try
        {
            Assert.True(downloaded.FilePath.StartsWith(HttpFileDownloader.StagingFolder +
                Path.DirectorySeparatorChar, StringComparison.Ordinal));
            Assert.DoesNotContain("/", downloaded.FileName);
            Assert.DoesNotContain("\\", downloaded.FileName);
        }
        finally { File.Delete(downloaded.FilePath); }
    }

    [Fact]
    public async Task FailedDownloadLeavesNoPublishedCacheFile()
    {
        string directory = Directory.CreateTempSubdirectory("lt-staging-").FullName;
        try
        {
            using var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new ByteArrayContent([1, 2, 3])
            };
            // Deliberately announce a shorter body so the size limit is
            // enforced during streaming after a partial .part file exists.
            response.Content.Headers.ContentLength = 2;
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                HttpFileDownloader.SaveResponseAsync(response, "480.manifest",
                    null, CancellationToken.None, directory, maxBytes: 2));
            Assert.Empty(Directory.GetFiles(directory));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
