using System.Text.Json;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class OverlaySteamAccessTests
{
    [Theory]
    [InlineData(true, "licensed", true)]
    [InlineData(false, "unlicensed", false)]
    [InlineData(null, "unknown", false)]
    public async Task NativeInstallIsAllowedOnlyForVerifiedSubscription(
        bool? subscribed, string expectedPhase, bool allowed)
    {
        int requests = 0;
        var check = new Func<long, CancellationToken, Task<bool?>>((id, _) =>
        {
            Assert.Equal(1888660, id);
            Interlocked.Increment(ref requests);
            return Task.FromResult(subscribed);
        });
        var service = new OverlaySteamAccess(CancellationToken.None, check);
        Assert.False(service.IsLicensed(1888660));
        Assert.True(service.Check(1888660));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (service.Snapshot().Single().Phase == "checking")
            await Task.Delay(10, timeout.Token);
        var state = Assert.Single(service.Snapshot());
        Assert.Equal(expectedPhase, state.Phase);
        Assert.Equal(allowed, state.Allowed);
        Assert.Equal(allowed, service.IsLicensed(1888660));
        Assert.Equal(1, requests);
    }

    [Theory]
    [InlineData(true, SteamFlipperHealth.Ready)]
    [InlineData(false, SteamFlipperHealth.ManifestPending)]
    [InlineData(null, SteamFlipperHealth.ManifestPending)]
    public void SteamIntegrationTracksLibraryVisibilityNotSubscription(
        bool? appearsInLibrary, SteamFlipperHealth expected)
    {
        Assert.Equal(expected, SlsSteamHealthProbe.IntegrationStatus(appearsInLibrary));
    }

    [Fact]
    public void CannotCheckUnknownOrInvalidAppId()
    {
        var service = new OverlaySteamAccess(CancellationToken.None,
            (_, _) => Task.FromResult<bool?>(true));
        Assert.False(service.Check(0));
        Assert.False(service.Check(-1));
        Assert.False(service.Check((long)uint.MaxValue + 1));
        Assert.False(service.IsLicensed(2406770));
        Assert.Empty(service.Snapshot());
    }

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(false, true, false, true)]
    [InlineData(null, null, null, null)]
    public void SteamSubscriptionParserNeverConflatesMissingDataWithFalse(
        bool? input, bool? visible, bool? expected, bool? expectedVisible)
    {
        string value = input is null ? "{}" :
            "{\"sub\":" + (input == true ? "true" : "false") +
            ",\"overview\":" + (visible == true ? "true" : "false") + "}";
        using var result = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            result = new { result = new { value } }
        }));
        var parsed = SlsSteamHealthProbe.ReadSubscriptionResponse(result.RootElement);
        Assert.Equal(expected, parsed.Subscribed);
        Assert.Equal(expectedVisible, parsed.Visible);
    }
}
