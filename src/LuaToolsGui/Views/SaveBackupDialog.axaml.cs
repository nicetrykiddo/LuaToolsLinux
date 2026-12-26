using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using LuaToolsGui.Controls;
using LuaToolsGui.Services;

namespace LuaToolsGui.Views;

public partial class SaveBackupDialog : Window
{
    private readonly long? _appId;
    private readonly string _suggestedTitle;
    private SaveBackupTool.Tool? _tool;
    private bool _busy;
    private string? _previewTitle;
    private CancellationTokenSource? _previewStop;

    public SaveBackupDialog(string? suggestedGameTitle = null, long? appId = null)
    {
        InitializeComponent();
        _appId = appId;
        _suggestedTitle = suggestedGameTitle?.Trim() ?? "";
        GameTitle.Text = _suggestedTitle;
        Classes.Set("motionOn", DesktopMotion.Enabled);
        Opened += async (_, _) => await DetectAsync();
        Closing += (_, e) => { if (_busy) e.Cancel = true; };
        GameTitle.TextChanged += (_, _) =>
        {
            if (_previewTitle != GameTitle.Text?.Trim()) _previewTitle = null;
            UpdateButtons();
        };
    }

    private void UpdateButtons()
    {
        LocalButton.IsVisible = _appId is > 0 and <= uint.MaxValue;
        LocalButton.IsEnabled = !_busy && GameTitle.Text?.Trim() == _suggestedTitle;
        ManagerButton.IsEnabled = !_busy && _tool is not null;
        PreviewButton.IsEnabled = !_busy && _tool is not null;
        BackupButton.IsEnabled = !_busy && _tool is not null && _previewTitle is not null &&
            _previewTitle == GameTitle.Text?.Trim();
        CancelButton.IsEnabled = _previewStop is not null;
        GameTitle.IsEnabled = !_busy;
        SyncCloud.IsEnabled = !_busy && _tool is not null;
        RefreshButton.IsEnabled = !_busy;
        GetManagerButton.IsEnabled = !_busy;
        BusyIndicator.IsVisible = _busy;
    }

    private async void Local_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy || _appId is not (> 0 and <= uint.MaxValue)) return;
        _busy = true;
        UpdateButtons();
        try
        {
            Status.Text = "Saving a local copy…";
            var steam = new SteamService(new SettingsService(), new Platform.LinuxPlatformService());
            var path = await LocalSaveBackup.For(steam).WriteAsync((uint)_appId.Value, CancellationToken.None);
            Report.Text = path;
            Status.Text = "Local backup saved. Steam Cloud was unchanged.";
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _busy = false; UpdateButtons(); }
    }

    private async Task DetectAsync()
    {
        if (_busy) return;
        _busy = true;
        _previewTitle = null;
        UpdateButtons();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            _tool = await SaveBackupTool.DetectAsync(timeout.Token);
            Availability.Text = _tool is not null ? "Save manager detected. Configure local storage or cloud sync in Ludusavi." :
                "Ludusavi is optional for local backups. Install it for more save locations and cloud options.";
        }
        catch (Exception ex) { _tool = null; Availability.Text = "Detection failed: " + ex.Message; }
        finally { _busy = false; UpdateButtons(); }
    }

    private async void Refresh_Click(object? sender, RoutedEventArgs e) => await DetectAsync();

    private void Manager_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy || _tool is null) return;
        _previewTitle = null;
        UpdateButtons();
        try { SaveBackupTool.OpenManager(_tool); Status.Text = "Finish any open operation in the save manager before previewing saves."; }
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
        _previewTitle = null;
        if (preview) _previewStop = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        UpdateButtons();
        try
        {
            Status.Text = preview ? "Scanning game saves…" : "Backing up. Follow any confirmation dialogs.";
            Report.Text = "";
            var token = _previewStop?.Token ?? CancellationToken.None;
            if (preview && _appId is { } appId && title == _suggestedTitle)
            {
                var lookup = await SaveBackupTool.RunAsync(_tool, SaveBackupTool.LookupArguments(appId, title), token);
                if (SaveBackupTool.MatchedTitle(lookup) is { } match && match != title)
                {
                    GameTitle.Text = title = match;
                }
            }

            var args = SaveBackupTool.BackupArguments(title, preview, SyncCloud.IsChecked == true);
            var result = await SaveBackupTool.RunAsync(_tool, args, token);
            if (preview)
            {
                var (hasSaves, report) = SaveBackupTool.ReadPreview(result, title);
                if (hasSaves == true) _previewTitle = title;
                Report.Text = string.IsNullOrWhiteSpace(report) ? "No save files were listed." : report;
                Status.Text = hasSaves switch
                {
                    true => "Review the saves before creating a backup.",
                    false => "No saves matched this game. Check its title and Steam library location in Ludusavi.",
                    null => "The preview could not be verified. Review the report or open Ludusavi to continue."
                };
            }
            else
            {
                Report.Text = result.Output;
                Status.Text = result.ExitCode == 0
                    ? "Check the report for backup and cloud status."
                    : $"Save manager returned code {result.ExitCode}. Review the report and retry.";
            }
        }
        catch (OperationCanceledException) { _previewTitle = null; Status.Text = "Preview cancelled or timed out."; }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _previewStop?.Dispose(); _previewStop = null; _busy = false; UpdateButtons(); }
    }
}
