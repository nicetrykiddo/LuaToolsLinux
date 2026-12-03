using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SteamFlipperHealthTests
{
    private const string Loaded = """{"manifests":[{"appid":"2406770","removed":false}]}""";
    private const string Pending = """{"manifests":[]}""";

    [Fact]
    public void ReportsMissingManifestBeforeInjectionStatus() =>
        Assert.Equal(SteamFlipperHealth.ManifestPending,
            SteamFlipperHealthProbe.Assess(2406770, Pending, Status("7 depots injected", "working")));

    [Fact]
    public void ReportsMissingLiveRefreshSeparatelyFromInjection() =>
        Assert.Equal(SteamFlipperHealth.LibraryRefreshUnavailable,
            SteamFlipperHealthProbe.Assess(2406770, Loaded,
                Status("7 depots injected", "unavailable on this Steam build")));

    [Fact]
    public void ReportsInjectionFailure() =>
        Assert.Equal(SteamFlipperHealth.InjectionFailed,
            SteamFlipperHealthProbe.Assess(2406770, Loaded, Status("off: no pattern", "working")));

    [Fact]
    public void ReportsReadyOnlyWithInjectionAndRefresh() =>
        Assert.Equal(SteamFlipperHealth.Ready,
            SteamFlipperHealthProbe.Assess(2406770, Loaded, Status("7 depots injected", "working")));

    private static string Status(string injection, string refresh) =>
        System.Text.Json.JsonSerializer.Serialize(new
        {
            rows = new[]
            {
                new { label = "Depot injection", value = injection },
                new { label = "Live refresh", value = refresh },
            },
        });
}
