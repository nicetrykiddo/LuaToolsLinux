using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using LuaToolsGui.Controls;
using LuaToolsGui.Services;

namespace LuaToolsGui.Views;

public partial class SaveBackupDialog : Window
{
    private SaveBackupTool.Tool? _tool;
    private bool _busy;
    private string? _previewTitle;

    public SaveBackupDialog()
    {
        InitializeComponent();
        Classes.Set("motionOn", DesktopMotion.Enabled);
        Opened += async (_, _) => await DetectAsync();
        Closing += (_, e) => { if (_busy) e.Cancel = true; };
        GameTitle.TextChanged += (_, _) => { _previewTitle = null; UpdateButtons(); };
    }

    private void UpdateButtons()
    {
        ManagerButton.IsEnabled = !_busy && _tool is not null;
        PreviewButton.IsEnabled = !_busy && _tool is not null;
        BackupButton.IsEnabled = !_busy && _tool is not null && _previewTitle is not null &&
            _previewTitle == GameTitle.Text?.Trim();
        GameTitle.IsEnabled = !_busy;
        UseDrive.IsEnabled = !_busy;
    }

    private async Task DetectAsync()
    {
        if (_busy) return;
        _busy = true;
        UpdateButtons();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            _tool = await SaveBackupTool.DetectAsync(timeout.Token);
            Availability.Text = _tool is not null ? "Save manager detected. Configure Google Drive or local storage before backing up." :
                "Save manager not installed. Install the optional Ludusavi package or its official Flatpak, then refresh.";
        }
        catch (Exception ex) { _tool = null; Availability.Text = "Detection failed: " + ex.Message; }
        finally { _busy = false; UpdateButtons(); }
    }

    private async void Refresh_Click(object? sender, RoutedEventArgs e) => await DetectAsync();

    private void Manager_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy || _tool is null) return;
        try { SaveBackupTool.OpenManager(_tool); Status.Text = "Save manager opened. Finish any operation there before starting another backup."; }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private void GetManager_Click(object? sender, RoutedEventArgs e)
    {
        try { using var p = Process.Start(new ProcessStartInfo("https://github.com/mtkennerly/ludusavi") { UseShellExecute = true }); }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private async void Preview_Click(object? sender, RoutedEventArgs e) => await RunAsync(true);
    private async void Backup_Click(object? sender, RoutedEventArgs e) => await RunAsync(false);

    private async Task RunAsync(bool preview)
    {
        if (_busy || _tool is null) return;
        string title = GameTitle.Text?.Trim() ?? "";
        if (!preview && _previewTitle != title) return;
        _busy = true;
        UpdateButtons();
        try
        {
            Status.Text = preview ? "Scanning game saves…" : "Backing up. Follow any confirmation dialogs.";
            if (!preview) _previewTitle = null;
            var args = SaveBackupTool.BackupArguments(title, preview, UseDrive.IsChecked == true);
            var result = await SaveBackupTool.RunAsync(_tool, args);
            Report.Text = result.Output.Length == 0 ? "(No report was returned.)" : result.Output;
            if (preview && result.ExitCode == 0 && result.Output.Length > 0) _previewTitle = title;
            Status.Text = result.ExitCode == 0
                ? (preview ? "Preview finished. Review the listed saves before continuing." : "Save manager finished. Check the report for backup and cloud status.")
                : $"Save manager returned code {result.ExitCode}. Review the report and retry.";
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _busy = false; UpdateButtons(); }
    }
}
