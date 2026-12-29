using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class DropImportConcurrencyTests
{
    [Fact]
    public async Task SecondDropCannotReplacePendingConfirmationBatch()
    {
        // The guard runs before the importer and its network dependencies.
        var vm = new DropInstallViewModel(null!, null!, null!, null!)
        {
            IsConfirming = true
        };

        await vm.HandleDropAsync(["123.lua"]);

        Assert.True(vm.IsConfirming);
        Assert.True(vm.ResultFailed);
        Assert.Contains("Finish or cancel", vm.ResultText);
    }
}
