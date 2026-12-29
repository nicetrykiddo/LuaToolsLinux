using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class HttpServerServiceTests
{
    [Theory]
    [InlineData("GET", "/has/960990", true)]
    [InlineData("POST", "/has/960990", false)]
    [InlineData("OPTIONS", "/has/960990", false)]
    [InlineData("GET", "/has/0", false)]
    [InlineData("GET", "/has/4294967296", false)]
    [InlineData("GET", "/has/notanid", false)]
    [InlineData("GET", "/has/-1", false)]
    [InlineData("GET", "/has/960990/extra", false)]
    public void GetEndpointsRequireCorrectMethodAndPositiveSteamAppId(
        string method, string path, bool valid)
    {
        Assert.Equal(valid, HttpServerService.MatchGet(method, path,
            "/has/{appid}", out _));
    }

    [Theory]
    [InlineData("POST", "/remove/960990", true)]
    [InlineData("GET", "/remove/960990", false)]
    [InlineData("OPTIONS", "/remove/960990", false)]
    [InlineData("HEAD", "/remove/960990", false)]
    [InlineData("POST", "/remove/notanid", false)]
    public void DestructiveOperationsNeverRunThroughGetOrPreflight(
        string method, string path, bool valid)
    {
        bool matched = HttpServerService.MatchPost(method, path, "/remove/{appid}", out string appId);
        Assert.Equal(valid, matched);
        if (valid) Assert.Equal("960990", appId);
        else Assert.Equal("", appId);
    }

    [Theory]
    [InlineData("127.0.0.1:6767", true)]
    [InlineData("localhost:6767", true)]
    [InlineData("evil.example:6767", false)]
    [InlineData("127.0.0.1.evil.example:6767", false)]
    [InlineData("0.0.0.0:6767", false)]
    [InlineData(null, false)]
    public void RejectsDnsRebindingHostHeaders(string? host, bool trusted) =>
        Assert.Equal(trusted, HttpServerService.IsTrustedHost(host));

    [Theory]
    [InlineData("https://store.steampowered.com", "cross-site", true)]
    [InlineData("https://evil.example", "cross-site", false)]
    [InlineData("http://store.steampowered.com", "cross-site", false)]
    [InlineData("null", "cross-site", false)]
    [InlineData(null, "cross-site", false)]
    [InlineData(null, "same-origin", true)]
    [InlineData(null, null, true)]
    [InlineData("http://localhost:6767", "same-origin", true)]
    public void BrowserRequestsMustBeFromTrustedSteamStoreOrigin(
        string? origin, string? fetchSite, bool trusted) =>
        Assert.Equal(trusted, HttpServerService.IsTrustedBrowserRequest(origin, fetchSite));
    [Fact]
    public async Task LocalApiAcceptsSmallJsonBody()
    {
        using var body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "{\"source\":\"Ryuu\"}"));
        string json = await HttpServerService.ReadLimitedBodyAsync(body,
            System.Text.Encoding.UTF8);
        Assert.Equal("{\"source\":\"Ryuu\"}", json);
    }

    [Fact]
    public async Task LocalApiRejectsTooLargeBodyWithoutContentLength()
    {
        using var body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            new string('x', 8193)));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            HttpServerService.ReadLimitedBodyAsync(body, System.Text.Encoding.UTF8));
    }

    [Fact]
    public async Task LocalApiSupportsUnicodeInSmallBody()
    {
        const string json = "{\"name\":\"日本語\"}";
        using var body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
        Assert.Equal(json, await HttpServerService.ReadLimitedBodyAsync(
            body, System.Text.Encoding.UTF8));
    }

}
