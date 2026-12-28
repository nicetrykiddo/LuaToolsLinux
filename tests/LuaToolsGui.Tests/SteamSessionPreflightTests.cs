using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SteamSessionPreflightTests
{
    [Theory]
    [InlineData("/home/test/.local/share/SLSsteam/SLSsteam.so")]
    [InlineData("/usr/lib/libSLSsteam.so")]
    [InlineData("/usr/lib/libSLSsteam.so (deleted)")]
    public void RecognizesSlssteamModuleInProcessMemoryMaps(string path)
    {
        string maps = $"7f0000-7f1000 r-xp 0000 00:01 100 {path}\n";
        Assert.True(SteamSessionPreflight.HasHook(maps));
    }

    [Theory]
    [InlineData("7f0000-7f1000 r-xp 0000 00:01 100 /usr/lib/steamclient.so\n")]
    [InlineData("7f0000-7f1000 r-xp 0000 00:01 100 /tmp/not-SLSsteam.so\n")]
    [InlineData("7f0000-7f1000 r-xp 0000 00:01 100 /tmp/SLSsteam.so.bak\n")]
    [InlineData("7f0000-7f1000 r-xp 0000 00:01 100 /tmp/libSLSsteam.so/unrelated\n")]
    [InlineData("")]
    public void DoesNotMistakeOtherModulesForHook(string maps)
    {
        Assert.False(SteamSessionPreflight.HasHook(maps));
    }

    [Theory]
    [InlineData("/usr/lib/libSLSsteam.so", true)]
    [InlineData("/usr/lib/libSLSsteam.so (deleted)", false)]
    [InlineData("/tmp/libSLSsteam.so", false)]
    public void ApiReadinessRequiresTheDetectedModulePath(string path, bool expected)
    {
        string maps = $"7f0000-7f1000 r-xp 0000 00:01 100 {path}\n";
        Assert.Equal(expected, SteamSessionPreflight.HasMappedModule(maps, "libSLSsteam.so", "/usr/lib/libSLSsteam.so"));
    }

    [Fact]
    public void LauncherOnlyHookMustNotPassNativeContentDownloadPreflight()
    {
        const string audit = "7f0000-7f1000 r-xp 0 00:01 100 /usr/lib/libSLSsteam.so\n";
        const string client = "7f1000-7f2000 r-xp 0 00:01 101 /home/user/.local/share/Steam/steamrt64/steamclient.so\n";
        Assert.False(SteamSessionPreflight.IsHookedContentClient(audit));
        Assert.False(SteamSessionPreflight.IsHookedContentClient(client));
        Assert.True(SteamSessionPreflight.IsHookedContentClient(audit + client));
        Assert.True(SteamSessionPreflight.IsHookedContentClient(audit + client,
            "/usr/lib/libSLSsteam.so"));
        Assert.False(SteamSessionPreflight.IsHookedContentClient(audit + client,
            "/tmp/SLSsteam.so"));
    }

    [Fact]
    public void CloudRedirectMustBeMappedSeparatelyFromAceSls()
    {
        const string slsOnly = "7f0000-7f1000 r-xp 0000 00:01 100 /home/test/.local/share/SLSsteam/SLSsteam.so\n";
        const string cloud = "7f1000-7f2000 r-xp 0000 00:01 200 /home/test/.local/share/CloudRedirect/x86_64/cloud_redirect.so\n";
        Assert.True(SteamSessionPreflight.HasHook(slsOnly));
        Assert.False(SteamSessionPreflight.HasCloudHook(slsOnly));
        Assert.True(SteamSessionPreflight.HasCloudHook(cloud));
        Assert.False(SteamSessionPreflight.HasHook(cloud));
        Assert.False(SteamSessionPreflight.HasCloudHook("7f1000 /tmp/not_cloud_redirect.so\n"));
    }

    [Fact]
    public void MissingCloudRedirectExplainsRequiredLauncherRestart()
    {
        string? detail = SteamSessionPreflight.Explain(
            SteamSessionPreflight.HookState.MissingCloud);
        Assert.NotNull(detail);
        Assert.Contains("CloudRedirect", detail);
        Assert.Contains("no installation was attempted", detail.ToLowerInvariant());
    }

    [Fact]
    public void UnhookedSteamRequiresAnExplicitUserRestart()
    {
        string? reason = SteamSessionPreflight.Explain(
            SteamSessionPreflight.HookState.Missing);
        Assert.NotNull(reason);
        Assert.Contains("Close Steam normally", reason);
        Assert.Null(SteamSessionPreflight.Explain(
            SteamSessionPreflight.HookState.Loaded));
        Assert.Null(SteamSessionPreflight.Explain(
            SteamSessionPreflight.HookState.Unknown));
    }
}
