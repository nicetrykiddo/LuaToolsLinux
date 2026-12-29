using System.Net.Http;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class CoverCacheSafetyTests
{
    [Theory]
    [InlineData("https://cdn.cloudflare.steamstatic.com/steam/apps/960990/header.jpg", true)]
    [InlineData("https://images.example.net/cover.jpg", true)]
    [InlineData("http://images.example.net/cover.jpg", false)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("https://username:password@images.example.net/cover.jpg", false)]
    [InlineData(null, false)]
    public void CoverRequestsRequireHttps(string? url, bool expected) =>
        Assert.Equal(expected, CoverCache.IsSafeCoverUrl(url));

    [Fact]
    public async Task NormalJpegResponseIsBufferedWithinBounds()
    {
        byte[] picture = new byte[1024];
        picture[0] = 0xFF;
        picture[1] = 0xD8;
        picture[2] = 0xFF;
        using var content = new ByteArrayContent(picture);
        Assert.Equal(picture, await CoverCache.ReadCoverBoundedAsync(content));
    }

    [Fact]
    public async Task OversizedCoverIsRejectedBeforeAllocatingItsPayload()
    {
        using var content = new ByteArrayContent(new byte[CoverCache.MaxCoverBytes + 1]);
        Assert.Null(await CoverCache.ReadCoverBoundedAsync(content));
    }
}
