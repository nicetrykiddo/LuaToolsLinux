using System.Net;
using System.Net.Http;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class AnalyticsConsentTests
{
    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Requests { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            LastBody = request.Content is null ? null :
                await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task AppLaunchNeverContactsAnalyticsWithoutOptIn()
    {
        string root = Directory.CreateTempSubdirectory("luatools-analytics-off-").FullName;
        try
        {
            var settings = new SettingsService(root);
            Assert.False(settings.AnonymousTelemetry);
            using var handler = new CountingHandler();
            using var client = new HttpClient(handler);
            var analytics = new AnalyticsService(settings, client);
            await analytics.TrackAppLaunchAsync();
            Assert.Equal(0, handler.Requests);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task ConsentedAppLaunchOnlySendsMinimalUsagePayload()
    {
        string root = Directory.CreateTempSubdirectory("luatools-analytics-on-").FullName;
        try
        {
            var settings = new SettingsService(root) { AnonymousTelemetry = true };
            Assert.True(new SettingsService(root).AnonymousTelemetry);
            using var handler = new CountingHandler();
            using var client = new HttpClient(handler);
            var analytics = new AnalyticsService(settings, client);
            await analytics.TrackAppLaunchAsync();
            Assert.Equal(1, handler.Requests);
            Assert.NotNull(handler.LastBody);
            Assert.Contains("App Launch", handler.LastBody);
            Assert.DoesNotContain("HubcapApiKey", handler.LastBody);
            Assert.DoesNotContain("auth.dat", handler.LastBody);
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
