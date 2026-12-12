using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public class NativeSteamOperationsTests : IDisposable
{
    private readonly DirectoryInfo _fixture = Directory.CreateTempSubdirectory();

    public void Dispose() => _fixture.Delete(recursive: true);

    [Fact]
    public void DefaultInstallUsesSteamWhenUpstreamApiIsUnavailable()
    {
        var enabled = new NativeSteamOperations.SlsOptions(true, new Dictionary<long, ulong>());
        var disabled = enabled with { ApiEnabled = false };
        var noPins = new Dictionary<long, string>();
        Assert.Equal(NativeSteamOperations.InstallRoute.SteamDialog,
            NativeSteamOperations.SelectInstallRoute(noPins, enabled, hasApiSession: false));
        Assert.Equal(NativeSteamOperations.InstallRoute.SteamDialog,
            NativeSteamOperations.SelectInstallRoute(noPins, disabled, hasApiSession: true));
        Assert.Equal(NativeSteamOperations.InstallRoute.SlsApi,
            NativeSteamOperations.SelectInstallRoute(noPins, enabled, hasApiSession: true));
        Assert.Equal("steam://install/1888660",
            NativeSteamOperations.Url(NativeSteamOperations.Operation.OpenInstallDialog, 1888660));
    }

    [Fact]
    public void PinnedInstallRequiresUpstreamManifestIdsAndAnActiveApi()
    {
        string path = Path.Combine(_fixture.FullName, "config.yaml");
        var pins = new Dictionary<long, string> { [1888661] = "17937580659911257226" };
        const string moon = "API: yes\nManifestPins:\n  1888660:\n    depots:\n      1888661: 17937580659911257226\n";
        File.WriteAllText(path, moon);
        var options = Assert.IsType<NativeSteamOperations.SlsOptions>(NativeSteamOperations.ReadSlsOptions(path));
        Assert.Equal(NativeSteamOperations.InstallRoute.DownloadDepots,
            NativeSteamOperations.SelectInstallRoute(pins, options, hasApiSession: true));

        string upstream = moon + "ManifestIds:\n  1888661: 17937580659911257226\n";
        File.WriteAllText(path, upstream);
        options = Assert.IsType<NativeSteamOperations.SlsOptions>(NativeSteamOperations.ReadSlsOptions(path));
        Assert.Equal(NativeSteamOperations.InstallRoute.DownloadDepots,
            NativeSteamOperations.SelectInstallRoute(pins, options, hasApiSession: false));
        Assert.Equal(NativeSteamOperations.InstallRoute.SlsApi,
            NativeSteamOperations.SelectInstallRoute(pins, options, hasApiSession: true));
        Assert.Equal(upstream, File.ReadAllText(path));
    }

    [Theory]
    [InlineData("API: yes\nAPI: no\n")]
    [InlineData("API: yes\nManifestIds: {1888661: 0}\n")]
    [InlineData("API: yes\nManifestIds: {1888661: [1, 2]}\n")]
    [InlineData("API: yes\nManifestIds: nope\n")]
    public void InvalidSettingsCannotActivateAnApiRoute(string text)
    {
        string path = Path.Combine(_fixture.FullName, "config.yaml");
        File.WriteAllText(path, text);
        Assert.Null(NativeSteamOperations.ReadSlsOptions(path));
        Assert.Equal(text, File.ReadAllText(path));
    }
    [Theory]
    [InlineData(1888660)]
    [InlineData(2406770)]
    public void OpensSteamLibraryWithoutManagingGameInstallation(long appId)
    {
        Assert.Equal($"steam://nav/games/details/{appId}",
            NativeSteamOperations.Url(NativeSteamOperations.Operation.OpenLibrary, appId));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(4294967296L)]
    public void RejectInvalidAppIds(long id)
    {
        Assert.Null(NativeSteamOperations.Url(NativeSteamOperations.Operation.OpenLibrary, id));
    }

    [Fact]
    public void OpensDownloadsForManifestProgress()
    {
        Assert.Equal("steam://open/downloads",
            NativeSteamOperations.Url(NativeSteamOperations.Operation.OpenDownloads));
    }
}
