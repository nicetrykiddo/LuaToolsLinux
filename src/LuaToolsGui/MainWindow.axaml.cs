using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LuaToolsGui.Controls;
using LuaToolsGui.Services;
using LuaToolsGui.Services.AppInfo;
using LuaToolsGui.Services.Downloads;
using LuaToolsGui.ViewModels;
using LuaToolsGui.Views;
using Microsoft.Extensions.DependencyInjection;

namespace LuaToolsGui;

public partial class MainWindow : Window
{
    private readonly SettingsService _settings;
    private readonly MainViewModel _vm;
    private readonly IServiceProvider _services;
    private readonly DispatcherTimer _protocolTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool _handlingProtocol;
    private bool _refreshingSharedState;
    private DateTime? _settingsWrite;
    private DateTime? _authWrite;
    private (string? Directory, DateTime Modified)? _importDirectory;
    private (long AppId, DateTime Lua, DateTime Index)? _activeBuildFiles;
    private EventHandler<RoutedEventArgs>? _toastClick;

    public MainWindow(MainViewModel viewModel, IServiceProvider services, SettingsService settings)
    {
        _settings = settings;
        _vm = viewModel;
        _services = services;
        InitializeComponent();
        // Steam's overlay may start this process only as a background download
        // worker. Do not show another desktop window over the Steam client.
        if (Program.StartMinimized) { ShowInTaskbar = false; WindowState = WindowState.Minimized; }
        string iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "icon.png");
        if (System.IO.File.Exists(iconPath))
            SidebarIcon.Source = new Avalonia.Media.Imaging.Bitmap(iconPath);
        Classes.Set("motionOn", DesktopMotion.Enabled);
        this.FindControl<OnboardingView>("OnboardingOverlay")!.DataContext = viewModel.Onboarding;
        DataContext = viewModel;
        WireNavigation();
        _services.GetRequiredService<ToastService>().Attach(PresentToast);
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            this.FindControl<Border>("ToastHost")!.IsVisible = false;
        };
        _protocolTimer.Tick += async (_, _) =>
        {
            if (OperatingSystem.IsLinux() && ProtocolService.TakeActivation()) RestoreFromTray();
            if (_handlingProtocol) return;
            string? url = ProtocolService.TryReadPending();
            if (url is not null) await HandleProtocolAsync(url);
            else if (OperatingSystem.IsLinux()) await RefreshSharedStateAsync();
        };

        Loaded += async (_, _) =>
        {
            if (Program.StartMinimized) Hide();
            if (!Program.SmokeTest) _protocolTimer.Start();
            Navigate(typeof(HomeView));
            try { await viewModel.InitializeAsync(); }
            catch { /* auth restore failed (e.g. offline). UI still loads as guest */ }
            if (Program.SmokeTest)
            {
                await RunSmokeAsync();
                return;
            }
            var cache = _services.GetRequiredService<CacheService>();
            viewModel.Onboarding.RefreshHome = () =>
                _services.GetRequiredService<HomeViewModel>().LoadAsync();
            if (!cache.OnboardingComplete && Program.StartupUrl is null)
                await viewModel.Onboarding.InitializeFirstRunAsync();
            if (Program.StartupUrl is { } startup)
            {
                Program.StartupUrl = null;
                await HandleProtocolAsync(startup);
            }
        };
        Closed += (_, _) => { _protocolTimer.Stop(); _toastTimer.Stop(); };
    }

    private async Task RefreshSharedStateAsync()
    {
        if (_refreshingSharedState) return;
        _refreshingSharedState = true;
        try
        {
            var page = PageHost.Content;
            DateTime settingsWrite = File.GetLastWriteTimeUtc(Path.Combine(AppPaths.DataDir, "settings.json"));
            DateTime authWrite = File.GetLastWriteTimeUtc(Path.Combine(AppPaths.DataDir, "auth.dat"));
            if (_settingsWrite is { } oldSettings && settingsWrite != oldSettings)
            {
                _settings.Reload();
                if (page is SettingsView) _services.GetRequiredService<SettingsViewModel>().ReloadSharedSettings();
            }
            if (_authWrite is { } oldAuth && authWrite != oldAuth)
                _services.GetRequiredService<AuthService>().ReloadSavedSession();
            _settingsWrite = settingsWrite;
            _authWrite = authWrite;

            var vault = _services.GetRequiredService<LuaVault>();
            var builds = page is BuildsView ? _services.GetRequiredService<BuildsViewModel>() : null;
            var manage = page is ManageView ? _services.GetRequiredService<ManageViewModel>() : null;
            var activeBuild = builds?.ActiveGame;
            if (activeBuild is not null)
            {
                string? lua = vault.LivePath(activeBuild.AppId);
                var files = (activeBuild.AppId, lua is null ? DateTime.MinValue : File.GetLastWriteTimeUtc(lua),
                    File.GetLastWriteTimeUtc(vault.IndexPath(activeBuild.AppId)));
                if (_activeBuildFiles is { } previous && previous.AppId == activeBuild.AppId && previous != files)
                    builds!.RefreshExternalApp();
                _activeBuildFiles = files;
            }
            else _activeBuildFiles = null;

            string? importDirectory = _services.GetRequiredService<SteamService>().StPlugInDir;
            var importStamp = (importDirectory, importDirectory is null ? DateTime.MinValue : Directory.GetLastWriteTimeUtc(importDirectory));
            // A page load or an editor already in progress gets priority. Check again next tick.
            if (manage?.IsLoading == true || builds is { IsLoading: true } ||
                builds is { IsEditing: true } || builds is { IsRenaming: true }) return;
            bool importsChanged = _importDirectory is { } previousImport && previousImport != importStamp;
            _importDirectory = importStamp;
            if (!importsChanged) return;
            switch (page)
            {
                case HomeView:
                    await _services.GetRequiredService<HomeViewModel>().RefreshLibraryAsync();
                    break;
                case ManageView:
                    await manage!.LoadAsync(keepSelection: true);
                    break;
                case BuildsView:
                    await builds!.LoadAsync(keepSelection: true);
                    break;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        finally { _refreshingSharedState = false; }
    }

    private async Task RunSmokeAsync()
    {
        try
        {
            if (Environment.GetEnvironmentVariable("LUATOOLS_UI_CAPTURE") == "1")
                await Task.Delay(5000);
            UpdateLayout();
            foreach (string name in new[] { "NavAdd", "NavManage", "NavBuilds", "NavMode",
                         "NavFixes", "NavPlugin", "NavDownloads", "NavSettings" })
                if (this.FindControl<Button>(name)?.IsEnabled != true)
                    throw new InvalidOperationException("Navigation button is disabled: " + name);
            Type[] pages = [typeof(HomeView), typeof(DownloadView), typeof(ManageView),
                typeof(BuildsView), typeof(ModeView), typeof(FixesView),
                typeof(PluginView), typeof(DownloadsView), typeof(SettingsView)];
            foreach (var page in pages)
            {
                Navigate(page);
                UpdateLayout();
                if (this.FindControl<ContentControl>("PageHost")?.Content?.GetType() != page)
                    throw new InvalidOperationException("Navigation failed for " + page.Name);
                var names = new[] { "NavHome", "NavAdd", "NavManage", "NavBuilds", "NavMode",
                    "NavFixes", "NavPlugin", "NavDownloads", "NavSettings" };
                var selected = names.Where(name => this.FindControl<Button>(name)?.Classes.Contains("selected") == true).ToArray();
                var expected = names[Array.IndexOf(pages, page)];
                if (selected.Length != 1 || selected[0] != expected)
                    throw new InvalidOperationException("Incorrect sidebar selection for " + page.Name);
                if (page == typeof(FixesView) &&
                    this.FindControl<ContentControl>("PageHost")?.Content is FixesView fixes &&
                    fixes.FindControl<LuaToolsGui.Controls.SmoothScrollViewer>("GameScrollerViewport") is null)
                    throw new InvalidOperationException("Fixes scroll viewport missing");
                if (page == typeof(ManageView) &&
                    this.FindControl<ContentControl>("PageHost")?.Content is ManageView manage &&
                    manage.FindControl<LuaToolsGui.Controls.SmoothScrollViewer>("GameListViewport") is null)
                    throw new InvalidOperationException("Manage scroll viewport missing");
                await Task.Delay(100);
            }
            var notes = new FixNotes
            {
                Markdown = "# Test instructions\n\n1. Check " + new string('x', 300) + "\n2. Continue."
            };
            var noteWindow = new Window { Width = 360, Height = 260, Content = new ScrollViewer
            {
                Content = notes,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
            } };
            noteWindow.Show();
            noteWindow.UpdateLayout();
            var noteText = notes.GetVisualDescendants().OfType<SelectableTextBlock>().ToArray();
            if (noteText.Length != 3 || !noteText.Any(block => block.TextLayout.TextLines.Count > 1) ||
                noteText.Any(block => block.TextLayout.Width > block.Bounds.Width + 1))
                throw new InvalidOperationException("Fix notes did not wrap inside the available width.");
            noteWindow.Close();

            // Instantiate and lay out the parity editor inside Xvfb, without editing Steam files.
            var toolsDialog = new GameToolsDialog(
                _services.GetRequiredService<Services.GameData.GameStatsService>(),
                _services.GetRequiredService<Services.GameData.PlaytimeService>(),
                480, "Smoke test game");
            toolsDialog.Show();
            toolsDialog.UpdateLayout();
            if (toolsDialog.FindControl<ListBox>("AchievementList") is null ||
                toolsDialog.FindControl<ListBox>("StatList") is null ||
                toolsDialog.FindControl<TextBox>("PlaytimeMinutes") is null ||
                toolsDialog.FindControl<Button>("SaveStats") is null)
                throw new InvalidOperationException("Game tools dialog controls did not initialize.");
            toolsDialog.Close();

            var launchService = new LaunchOptionsService(() => null, () => false, () => { }, () => { },
                _services.GetRequiredService<LaunchModStore>(), backupDir: null);
            var launchViewModel = new LaunchOptionsViewModel(launchService, _services.GetRequiredService<ToastService>());
            var launchDialog = new LaunchOptionsDialog(launchViewModel, 480, "Smoke test game");
            var launchClosed = launchDialog.ShowDialog(this);
            for (int attempt = 0; attempt < 80 && launchViewModel.IsLoading; attempt++)
                await Task.Delay(25);
            var loadMessage = launchDialog.FindControl<TextBlock>("LoadMessage");
            if (launchViewModel.AppId != 480 || launchViewModel.IsLoading ||
                loadMessage is not { IsVisible: true } || string.IsNullOrWhiteSpace(loadMessage.Text))
                throw new InvalidOperationException("The Launch Options dialog did not show the missing cache message.");
            launchDialog.Close();
            await launchClosed;

            Console.WriteLine("Full GUI smoke passed: " + pages.Length + " pages, wrapping fix notes, and game-data and Launch Options dialogs");
            Environment.Exit(0);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Full GUI smoke failed: " + ex);
            Environment.Exit(1);
        }
    }

    private void WireNavigation()
    {
        _vm.NavigateToHome = () => Navigate(typeof(HomeView));
        _vm.NavigateToDownload = NavigateToAdd;
        _vm.NavigateToManage = NavigateToManage;
        _vm.NavigateToBuilds = NavigateToBuilds;
        _vm.NavigateToMode = NavigateToMode;
        _vm.NavigateToFixes = NavigateToFixes;
        _vm.NavigateToPlugin = NavigateToPlugin;
        _vm.NavigateToDownloads = NavigateToDownloads;
        _vm.NavigateToSettings = NavigateToSettings;

        var home = _services.GetRequiredService<HomeViewModel>();
        home.NavigateToGame = id => _ = OpenGameAsync(id);
        home.NavigateToPlugin = NavigateToPlugin;
        home.NavigateToManage = NavigateToManage;
        home.NavigateToSettings = NavigateToSettings;
        home.NavigateToMode = NavigateToMode;

        var add = _services.GetRequiredService<DownloadViewModel>();
        add.NavigateToGame = id => _ = OpenGameAsync(id);
        add.RequestSignIn = () => _services.GetRequiredService<AuthService>().SignInAsync();

        var manage = _services.GetRequiredService<ManageViewModel>();
        manage.NavigateToAdd = id =>
        {
            NavigateToAdd();
            add.SeedSearch(id);
        };
        manage.NavigateToBuilds = id => _ = OpenBuildsAsync(id);
        manage.OpenLaunchOptions = (id, name) =>
        {
            var dialog = new LaunchOptionsDialog(_services.GetRequiredService<LaunchOptionsViewModel>(), id, name);
            _ = dialog.ShowDialog(this);
        };

        manage.OpenGameTools = (id, name) =>
        {
            var dialog = new GameToolsDialog(
                _services.GetRequiredService<Services.GameData.GameStatsService>(),
                _services.GetRequiredService<Services.GameData.PlaytimeService>(), id, name);
            _ = dialog.ShowDialog(this);
        };

        var builds = _services.GetRequiredService<BuildsViewModel>();
        builds.NavigateToManage = id => _ = OpenGameAsync(id);
        builds.RequestShowDownloads = NavigateToDownloads;
        _services.GetRequiredService<DownloadsViewModel>().RevealItem = item =>
        {
            if (item.Job.Kind is DownloadKind.DenuvoFix or DownloadKind.DenuvoManifest) NavigateToFixes();
            else if (item.Job.Kind == DownloadKind.Depot) NavigateToBuilds();
            else NavigateToAdd();
        };
        _services.GetRequiredService<FixesViewModel>().RequestSignIn =
            () => _services.GetRequiredService<AuthService>().SignInAsync();
        var settings = _services.GetRequiredService<SettingsViewModel>();
        settings.RequestSignIn = () => _services.GetRequiredService<AuthService>().SignInAsync();
        settings.RequestShowWindow = RestoreFromTray;
        settings.RequestOpenSetup = () => _vm.Onboarding.OpenSetup(review: true);
        _vm.Onboarding.RequestSettings = NavigateToSettings;
    }

    private async Task OpenGameAsync(long appId)
    {
        NavigateToManage();
        await _services.GetRequiredService<ManageViewModel>().OpenDetailForAppIdAsync(appId);
    }

    private async Task OpenBuildsAsync(long appId)
    {
        NavigateToBuilds();
        await _services.GetRequiredService<BuildsViewModel>().SelectAppAsync(appId);
    }

    private async Task HandleProtocolAsync(string url)
    {
        _handlingProtocol = true;
        try
        {
            var (action, appId, silent) = ProtocolService.Parse(url);
            if (action is null || appId is null) return;
            // A silent install is explicitly headless; do not steal focus or unhide the window.
            if (!silent) RestoreFromTray();
            switch (action)
            {
                case "game":
                case "manage":
                    await OpenGameAsync(appId.Value);
                    break;
                case "fix":
                    NavigateToFixes();
                    await _services.GetRequiredService<FixesViewModel>().OpenForAppIdAsync(appId.Value);
                    break;
                case "add":
                    NavigateToAdd();
                    _services.GetRequiredService<DownloadViewModel>().SeedSearch(appId.Value);
                    break;
                case "builds":
                    await OpenBuildsAsync(appId.Value);
                    break;
                case "depot-download":
                    NavigateToBuilds();
                    var depotPicker = _services.GetRequiredService<BuildsViewModel>();
                    if (!await depotPicker.OpenDepotPickerForAppAsync(appId.Value))
                        _services.GetRequiredService<ToastService>().Show(
                            "Download game files",
                            "Could not load this game's depot list. Import its Lua or refresh depot metadata first.",
                            error: true);
                    break;
                case "downloads":
                    NavigateToDownloads();
                    break;
                case "settings":
                    NavigateToSettings();
                    break;
                case "saves":
                    NavigateToSettings();
                    string? name = _services.GetRequiredService<SteamLibraryService>()
                        .EnumerateTracked().FirstOrDefault(item => item.AppId == appId.Value)?.Name;
                    await new SaveBackupDialog(name, appId.Value).ShowDialog(this);
                    break;
                case "mode":
                    NavigateToMode();
                    break;
                case "plugin":
                    NavigateToPlugin();
                    break;
                case "launch-options":
                    var dialog = new LaunchOptionsDialog(
                        _services.GetRequiredService<LaunchOptionsViewModel>(),
                        appId.Value, appId.Value.ToString());
                    await dialog.ShowDialog(this);
                    break;
                case "install":
                    if (!silent) NavigateToAdd();
                    await _services.GetRequiredService<DownloadViewModel>().ProtocolInstall(appId.Value,
                        silent ? (message, error) => _services.GetRequiredService<ToastService>()
                            .Show("LuaTools", message, error) : null);
                    break;
            }
        }
        finally { _handlingProtocol = false; }
    }

    private void PresentToast(ToastRequest toast)
    {
        this.FindControl<TextBlock>("ToastTitle")!.Text = toast.Title;
        this.FindControl<TextBlock>("ToastMessage")!.Text = toast.Message;
        var button = this.FindControl<Button>("ToastAction")!;
        if (_toastClick is not null) button.Click -= _toastClick;
        button.IsVisible = toast.OnAction is not null;
        button.Content = toast.ActionLabel;
        _toastClick = (sender, args) =>
        {
            this.FindControl<Border>("ToastHost")!.IsVisible = false;
            toast.OnAction?.Invoke();
        };
        button.Click += _toastClick;
        var toastHost = this.FindControl<Border>("ToastHost")!;
        toastHost.IsVisible = true;
        DesktopMotion.Play(toastHost, 210, 10);
        _toastTimer.Stop();
        if (toast.OnAction is null) _toastTimer.Start();
    }

    public void Navigate(Type pageType)
    {
        var host = this.FindControl<ContentControl>("PageHost");
        if (host is null) return;
        var page = _services?.GetService(pageType) ?? (Control)Activator.CreateInstance(pageType)!;
        bool changedPage = !ReferenceEquals(host.Content, page);
        host.Content = page;
        if (changedPage) DesktopMotion.Play(host, 190, 6);
        foreach (var (name, type) in new (string, Type)[]
        {
            ("NavHome", typeof(HomeView)), ("NavAdd", typeof(DownloadView)),
            ("NavManage", typeof(ManageView)), ("NavBuilds", typeof(BuildsView)),
            ("NavMode", typeof(ModeView)), ("NavFixes", typeof(FixesView)),
            ("NavPlugin", typeof(PluginView)), ("NavDownloads", typeof(DownloadsView)),
            ("NavSettings", typeof(SettingsView)),
        })
            this.FindControl<Button>(name)?.Classes.Set("selected", pageType == type);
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
        ShowInTaskbar = true;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    public void StartSilent() { }

    public void ShowInstallNotification(string message, bool error) { }

    private async void RestartSteam_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        // Restarting the user's game client is destructive to in-flight Steam
        // downloads and running games, even if LuaTools has no active queue item.
        var answer = await LuaToolsGui.Platform.DialogService.ShowAsync(
            "Restart Steam now? Running games will close and active Steam downloads may be interrupted.",
            "Restart Steam",
            LuaToolsGui.Platform.DialogButton.YesNo,
            LuaToolsGui.Platform.DialogIcon.Warning,
            LuaToolsGui.Platform.DialogResult.No);
        if (answer == LuaToolsGui.Platform.DialogResult.Yes)
            vm.RestartSteamCommand.Execute(null);
    }
}
