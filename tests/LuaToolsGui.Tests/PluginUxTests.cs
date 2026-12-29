using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class PluginUxTests
{
    [Fact]
    public void LinuxUsesRealIntegrationActionsInsteadOfWindowsPluginLabels()
    {
        if (!OperatingSystem.IsLinux()) return;
        var model = new PluginViewModel(null!, null!);
        Assert.Equal("Enable Store integration", model.InstallButtonText);
        Assert.Equal("Disable integration", model.UninstallButtonText);
        Assert.Equal("Refresh status", model.RefreshButtonText);
        model.IsInstalled = true;
        Assert.Equal("Repair integration", model.InstallButtonText);
        Assert.Contains("Steam session", model.Footer);
    }
}
