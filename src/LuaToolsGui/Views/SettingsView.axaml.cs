using Avalonia.Controls;
using Avalonia.Input;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

public partial class SettingsView : UserControl
{
    private readonly SettingsViewModel _vm;

    public SettingsView(SettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        _vm = viewModel;
        Loaded += (_, _) => _vm.OnViewLoaded();
    }

    private void OpenHubcap_Click(object? sender, PointerPressedEventArgs e) =>
        _vm.OpenHubcapCommand.Execute(null);
}
