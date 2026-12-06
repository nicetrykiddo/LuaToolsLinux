using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Interactivity;
using LuaToolsGui.Controls;
using LuaToolsGui.Services;

namespace LuaToolsGui.Views;

public partial class HealthDialog : Window
{
    private bool _running;
    private bool _closed;
    public bool OpenSetupRequested { get; private set; }

    public HealthDialog()
    {
        InitializeComponent();
        Classes.Set("motionOn", DesktopMotion.Enabled);
        Opened += async (_, _) => await RefreshAsync();
        Closed += (_, _) => _closed = true;
    }

    private async void Refresh_Click(object? sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        if (_running) return;
        _running = true;
        RefreshButton.IsEnabled = false;
        Status.Text = "Running local checks…";
        try
        {
            string report = await Task.Run(async () =>
            {
                using var output = new StringWriter();
                output.WriteLine($"OS: {RuntimeInformation.OSDescription}");
                output.WriteLine($"Architecture: {RuntimeInformation.ProcessArchitecture}");
                output.WriteLine($"Runtime: {RuntimeInformation.FrameworkDescription}");
                output.WriteLine($"Desktop: {Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "unknown"}");
                output.WriteLine($"Session: {Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? "unknown"}");
                output.WriteLine();
                LinuxDoctor.Print(output);
                output.WriteLine();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                try
                {
                    var manager = await SaveBackupTool.DetectAsync(timeout.Token);
                    output.WriteLine(manager is null ? "Optional save manager: not installed" : "Optional save manager: detected");
                }
                catch { output.WriteLine("Optional save manager: detection failed"); }
                output.WriteLine("Google Drive sync: configure and verify in Game save backups.");
                output.WriteLine("Repair: open graphical setup for missing configuration. Install missing packages with your package manager.");
                return output.ToString();
            });
            if (_closed) return;
            Report.Text = report;
            Status.Text = "Checks finished. Review individual results; this is not a game-launch test.";
        }
        catch (Exception ex) { if (!_closed) Status.Text = "Diagnostics failed: " + ex.Message; }
        finally { _running = false; if (!_closed) RefreshButton.IsEnabled = true; }
    }

    private void Setup_Click(object? sender, RoutedEventArgs e)
    {
        OpenSetupRequested = true;
        Close();
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}
