using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SignedDownloadUrlSafetyTests
{
    private sealed class RedirectHandler : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage req, CancellationToken ct)
        {
            Requests++;
            if (Requests == 1)
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "{\\"url\\":\\"https://files.example.com/signed.zip?token=redacted\\"}")
                });
            if (Requests == 2)
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Redirect)
                {
                    Headers = { Location = new Uri("http://evil.example.com/steal?token=redacted") }
                });
            throw new InvalidOperationException("Insecure URL was contacted.");
        }
    }

    [Fact]
    public async Task SignedUrlRedirectCannotMakeAnHttpRequestToPlaintextHost()
    {
        using var handler = new RedirectHandler();
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.example.com/") };
        var api = new LuaToolsApiClient(client, () => Task.FromResult("test-token"), null!, new CoverCache());
        await Assert.ThrowsAsync<ApiException>(() =>
            api.DownloadDenuvoAsync("fix-1", "fix", "signed.zip", null, CancellationToken.None));
        Assert.Equal(2, handler.Requests);
    }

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
