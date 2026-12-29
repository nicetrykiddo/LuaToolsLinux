using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class LoginCodeUxTests
{
    [Theory]
    [InlineData("",false,false)]
    [InlineData("AB12",false,false)]
    [InlineData("ABC123",false,true)]
    [InlineData("ABC123",true,false)]
    [InlineData("AB 123",false,false)]
    [InlineData("ABC1234",false,false)]
    public void RedeemButtonOnlyEnablesForValidInput(string code,bool busy,bool expected) =>
        Assert.Equal(expected,SettingsViewModel.IsCodeReady(code,busy));
}
