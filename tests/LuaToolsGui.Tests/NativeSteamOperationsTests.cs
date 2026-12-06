using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public class NativeSteamOperationsTests
{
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
