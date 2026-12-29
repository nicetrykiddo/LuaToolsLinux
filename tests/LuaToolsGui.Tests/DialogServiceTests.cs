using LuaToolsGui.Platform;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class DialogServiceTests
{
    [Theory]
    [InlineData(DialogButton.YesNo, DialogResult.No)]
    [InlineData(DialogButton.YesNoCancel, DialogResult.Cancel)]
    [InlineData(DialogButton.OKCancel, DialogResult.Cancel)]
    [InlineData(DialogButton.OK, DialogResult.OK)]
    public void ClosingDialogWithoutChoosingUsesSafeResult(DialogButton buttons, DialogResult expected)
    {
        Assert.Equal(expected, DialogService.DismissResult(buttons));
    }
}
