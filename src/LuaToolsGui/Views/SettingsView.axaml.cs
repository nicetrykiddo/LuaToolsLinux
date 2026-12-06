using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using System.Diagnostics;
using LuaToolsGui.Services;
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

    private async void Saves_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window owner)
            await new SaveBackupDialog().ShowDialog(owner);
    }

    private async void Health_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        var dialog = new HealthDialog();
        await dialog.ShowDialog(owner);
        if (dialog.OpenSetupRequested) _vm.OpenSetupCommand.Execute(null);
    }

    private async void ReleaseCheck_Click(object? sender, RoutedEventArgs e)
    {
        ReleaseCheckButton.IsEnabled = false;
        ReleaseCheckStatus.Text = "Checking official releases…";
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            ReleaseCheckStatus.Text = await ReleaseCheck.CheckAsync(timeout.Token);
        }
        catch (Exception ex) { ReleaseCheckStatus.Text = "Update check failed: " + ex.Message; }
        finally { ReleaseCheckButton.IsEnabled = true; }
    }

    private void Releases_Click(object? sender, RoutedEventArgs e)
    {
        try { using var p = Process.Start(new ProcessStartInfo(ReleaseCheck.ReleasesPage) { UseShellExecute = true }); }
        catch (Exception ex) { ReleaseCheckStatus.Text = ex.Message; }
    }

    private void OpenHubcap_Click(object? sender, PointerPressedEventArgs e) =>
        _vm.OpenHubcapCommand.Execute(null);
}
