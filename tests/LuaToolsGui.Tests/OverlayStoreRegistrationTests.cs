using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class OverlayStoreRegistrationTests
{
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void OnlySuccessfulLuaImportRequestsSteamRegistration(
        bool importSucceeded, bool hasLua, bool shouldRegister)
    {
        Assert.Equal(shouldRegister,
            OverlayStoreAdd.ShouldRequestSteamRegistration(importSucceeded, hasLua));
    }
}
