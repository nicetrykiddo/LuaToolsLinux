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
    private readonly SettingsService _settings;
    private readonly UpdateService _updates;

    public SettingsView(SettingsViewModel viewModel, SettingsService settings, UpdateService updates)
    {
        InitializeComponent();
        DataContext = viewModel;
        _vm = viewModel;
        _settings = settings;
        _updates = updates;
        ReleaseChannelPicker.SelectedIndex = settings.UpdateChannel == "Beta" ? 1 : 0;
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

    private void ReleaseChannel_Changed(object? sender,
        Avalonia.Controls.SelectionChangedEventArgs e)
    {
        if (_settings is null) return;
        _settings.UpdateChannel = ReleaseChannelPicker.SelectedIndex == 1 ? "Beta" : "Stable";
    }

    private async void ReleaseCheck_Click(object? sender, RoutedEventArgs e)
    {
        ReleaseCheckButton.IsEnabled = false;
        ReleaseCheckStatus.Text = "Checking official releases…";
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await _updates.CheckAndStageAsync(manual: true);
            ReleaseCheckStatus.Text = _updates.HasStagedUpdate
                ? "Verified update downloaded. It will install after LuaTools exits."
                : _updates.PackageRevisionStatus ??
                  await ReleaseCheck.CheckAsync(timeout.Token, _settings.UpdateChannel);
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
