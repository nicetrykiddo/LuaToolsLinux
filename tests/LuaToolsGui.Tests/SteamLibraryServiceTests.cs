using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SteamLibraryServiceTests
{
    [Fact]
    public void InstallDirMustStayInsideSteamCommon()
    {
        string library = Path.Combine(Path.GetTempPath(), "luatools-library");
        string expected = Path.GetFullPath(Path.Combine(library, "steamapps", "common", "Example"));
        Assert.Equal(expected, SteamLibraryService.ResolveGameFolder(library, "Example"));
        Assert.Null(SteamLibraryService.ResolveGameFolder(library, ".."));
        Assert.Null(SteamLibraryService.ResolveGameFolder(library, "../../outside"));
        Assert.Null(SteamLibraryService.ResolveGameFolder(library, "/tmp/outside"));
    }
}
