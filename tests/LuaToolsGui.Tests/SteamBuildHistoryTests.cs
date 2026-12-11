using System.Net;
using System.Text;
using System.Xml.Linq;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SteamBuildHistoryTests
{
    private const string Rss = """
        <?xml version="1.0" encoding="utf-8"?>
        <rss version="2.0"><channel>
        <item><title>Bodycam PATCH NOTES V0.9.2</title>
          <link>https://steamdb.info/patchnotes/26975234/</link>
          <pubDate>Fri, 27 Nov 2026 14:38:00 GMT</pubDate>
        </item>
        <item><title>Bodycam PATCH NOTES V0.9.1</title>
          <link>https://steamdb.info/patchnotes/26707677/</link>
          <pubDate>Mon, 16 Nov 2026 16:55:00 GMT</pubDate>
        </item>
        <item><title>Untrusted domain</title>
          <link>https://evil.invalid/patchnotes/777/</link></item>
        <item><title>Duplicate</title>
          <link>https://steamdb.info/patchnotes/26707677/</link></item>
        </channel></rss>
        """;

    [Fact]
    public void ParsesVerifiedBuildIdsAndDatesWithoutInventingManifestIds()
    {
        var builds = SteamBuildHistory.Parse(XDocument.Parse(Rss));
        Assert.Equal(2, builds.Length);
        Assert.Equal("26975234", builds[0].Id);
        Assert.Equal("26707677", builds[1].Id);
        Assert.Equal("2026-11-16 16:55 UTC", builds[1].DateLabel);
        Assert.Equal("https://steamdb.info/patchnotes/26707677/", builds[1].Url);
    }

    [Fact]
    public void MissingDatesAreClearlyUnknown()
    {
        var xml = XDocument.Parse("<rss><channel><item><link>https://steamdb.info/patchnotes/123/</link></item></channel></rss>");
        var history = Assert.Single(SteamBuildHistory.Parse(xml));
        Assert.Equal("Date unknown", history.DateLabel);
    }

    [Fact]
    public async Task UsesOnDemandFeedAndCachesSuccessfulResults()
    {
        int calls = 0;
        var client = new HttpClient(new Stub((req, _) =>
        {
            Assert.Equal("https://steamdb.info/api/PatchnotesRSS/?appid=2406770", req.RequestUri?.ToString());
            Interlocked.Increment(ref calls);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(Rss, Encoding.UTF8, "application/rss+xml"),
            };
        }));
        var history = new SteamBuildHistory(client);
        var first = await history.GetAsync(2406770);
        var second = await history.GetAsync(2406770);
        Assert.True(first.Available);
        Assert.Equal(2, first.Builds.Length);
        Assert.Same(first, second);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task UnavailableFeedNeverPretendsHistoryIsComplete()
    {
        var history = new SteamBuildHistory(new HttpClient(new Stub((_, _) =>
            new HttpResponseMessage(HttpStatusCode.Forbidden))));
        var result = await history.GetAsync(2406770);
        Assert.False(result.Available);
        Assert.Empty(result.Builds);
        Assert.Contains("403", result.Error!);
        Assert.Contains("Open full history in your browser", result.Error!);
        Assert.Equal("https://steamdb.info/app/2406770/patchnotes/",
            SteamBuildHistory.HistoryUrl(2406770));
    }

    [Fact]
    public async Task OverlayHistoryChangesRequestIdentityEvenWhenCachedFailureIsUnchanged()
    {
        int calls = 0;
        var history = new SteamBuildHistory(new HttpClient(new Stub((_, _) =>
        {
            Interlocked.Increment(ref calls);
            return new HttpResponseMessage(HttpStatusCode.Forbidden);
        })));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var overlay = new OverlayBuildHistory(history, stop.Token);

        async Task<OverlayBuildHistory.State> CompleteRequest()
        {
            Assert.True(overlay.Load(2406770));
            while (Assert.Single(overlay.Snapshot()).Loading)
                await Task.Delay(10, stop.Token);
            return Assert.Single(overlay.Snapshot());
        }

        var first = await CompleteRequest();
        var second = await CompleteRequest();
        Assert.True(second.RequestId > first.RequestId);
        Assert.Equal(first.Message, second.Message);
        Assert.Equal(1, calls);
        Assert.Empty(second.Builds);
    }

    private sealed class Stub(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> callback)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(callback(request, ct));
    }
}
