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
    private CancellationTokenSource? _previewStop;

    public SaveBackupDialog(string? suggestedGameTitle = null)
    {
        InitializeComponent();
        if (!string.IsNullOrWhiteSpace(suggestedGameTitle))
            GameTitle.Text = suggestedGameTitle;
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
        CancelButton.IsEnabled = _previewStop is not null;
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

    private void Cancel_Click(object? sender, RoutedEventArgs e) => _previewStop?.Cancel();
    private async void Preview_Click(object? sender, RoutedEventArgs e) => await RunAsync(true);
    private async void Backup_Click(object? sender, RoutedEventArgs e) => await RunAsync(false);

    private async Task RunAsync(bool preview)
    {
        if (_busy || _tool is null) return;
        string title = GameTitle.Text?.Trim() ?? "";
        if (!preview && _previewTitle != title) return;
        _busy = true;
        if (preview) _previewStop = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        UpdateButtons();
        try
        {
            Status.Text = preview ? "Scanning game saves…" : "Backing up. Follow any confirmation dialogs.";
            if (!preview) _previewTitle = null;
            var args = SaveBackupTool.BackupArguments(title, preview, UseDrive.IsChecked == true);
            var result = await SaveBackupTool.RunAsync(_tool, args, _previewStop?.Token ?? CancellationToken.None);
            Report.Text = result.Output.Length == 0 ? "(No report was returned.)" : result.Output;
            if (preview && result.ExitCode == 0 && result.Output.Length > 0) _previewTitle = title;
            Status.Text = result.ExitCode == 0
                ? (preview ? "Preview finished. Review the listed saves before continuing." : "Save manager finished. Check the report for backup and cloud status.")
                : $"Save manager returned code {result.ExitCode}. Review the report and retry.";
        }
        catch (OperationCanceledException) { _previewTitle = null; Status.Text = "Preview cancelled or timed out."; }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _previewStop?.Dispose(); _previewStop = null; _busy = false; UpdateButtons(); }
    }
}
