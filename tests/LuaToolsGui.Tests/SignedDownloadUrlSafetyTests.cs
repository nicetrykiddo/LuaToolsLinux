using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SignedDownloadUrlSafetyTests
{
    [Theory]
    [InlineData("https://signed.r2.dev/download?X-Amz-Signature=abc", true)]
    [InlineData("https://example.com/file.zip", true)]
    [InlineData("http://signed.r2.dev/download?X-Amz-Signature=abc", false)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("https://user:password@example.com/file.zip", false)]
    [InlineData(null, false)]
    public void SignedFixAssetDownloadsMustUseHttps(string? url, bool allowed)
    {
        Assert.Equal(allowed, LuaToolsApiClient.IsSafeSignedDownloadUrl(url));
    }
}
