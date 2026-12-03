using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using LuaToolsGui.Services;
using LuaToolsGui.ViewModels;
using LuaToolsGui.Views;

namespace LuaToolsGui;

public partial class MainWindow : Window
{
    private readonly SettingsService _settings;
    private readonly MainViewModel _vm;
    private readonly IServiceProvider _services;

    public MainWindow(MainViewModel viewModel, IServiceProvider services, SettingsService settings)
    {
        _settings = settings;
        _vm = viewModel;
        _services = services;
        DataContext = viewModel;
        InitializeComponent();

        Loaded += async (_, _) =>
        {
            Navigate(typeof(HomeView));
            try { await viewModel.InitializeAsync(); }
            catch { /* auth restore failed (e.g. offline). UI still loads as guest */ }
        };
    }

    public void Navigate(Type pageType)
    {
        var host = this.FindControl<ContentControl>("PageHost");
        if (host is null) return;
        var page = _services?.GetService(pageType) ?? (Control)Activator.CreateInstance(pageType)!;
        host.Content = page;
    }

    public void NavigateToAdd() => Navigate(typeof(DownloadView));
    public void NavigateToDownloads() => Navigate(typeof(DownloadsView));
    public void NavigateToManage() => Navigate(typeof(ManageView));
    public void NavigateToBuilds() => Navigate(typeof(BuildsView));
    public void NavigateToSettings() => Navigate(typeof(SettingsView));
    public void NavigateToFixes() => Navigate(typeof(FixesView));
    public void NavigateToPlugin() => Navigate(typeof(PluginView));
    public void NavigateToMode() => Navigate(typeof(ModeView));

    public void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    public void StartSilent() { }

    public void ShowInstallNotification(string message, bool error) { }

    private void RestartSteam_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm) vm.RestartSteamCommand.Execute(null);
    }
}