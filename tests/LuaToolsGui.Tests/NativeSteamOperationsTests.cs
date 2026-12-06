using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public class NativeSteamOperationsTests
{
    [Theory]
    [InlineData(1888660, "steam://install/1888660", "steam://uninstall/1888660")]
    [InlineData(2406770, "steam://install/2406770", "steam://uninstall/2406770")]
    public void NativeSteamRequestsDoNotDependOnExternalCommandLineTools(
        long appId, string installUri, string removeUri)
    {
        Assert.Equal(installUri, NativeSteamOperations.Url(
            NativeSteamOperations.Operation.Install, appId));
        Assert.Equal(removeUri, NativeSteamOperations.Url(
            NativeSteamOperations.Operation.Uninstall, appId));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(4294967296L)]
    public void RejectInvalidAppIds(long id)
    {
        Assert.Null(NativeSteamOperations.Url(NativeSteamOperations.Operation.Install, id));
        Assert.Null(NativeSteamOperations.Url(NativeSteamOperations.Operation.Uninstall, id));
    }

    [Fact]
    public void SteamControlsUninstallAndDownloadConfirmation()
    {
        Assert.Equal("steam://open/downloads",
            NativeSteamOperations.Url(NativeSteamOperations.Operation.OpenDownloads));
        Assert.Contains("Steam", NativeSteamOperations.UninstallNote);
        Assert.Contains("Check Steam Downloads", NativeSteamOperations.InstallNote);
        Assert.False(NativeSteamOperations.MayUninstall(SteamLibraryService.InstallState.NotStarted));
        Assert.True(NativeSteamOperations.MayUninstall(SteamLibraryService.InstallState.Installed));
        Assert.True(NativeSteamOperations.MayUninstall(SteamLibraryService.InstallState.Downloading));
    }
}
