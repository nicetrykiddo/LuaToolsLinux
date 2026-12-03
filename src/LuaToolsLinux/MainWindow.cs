using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace LuaToolsLinux;

internal sealed class MainWindow : Window
{
    private readonly ContentControl _page = new();
    private readonly AuthSession _account = new();
    private readonly ManifestSourceClient _sources;
    private readonly FixesClient _fixes;
    private string? _pendingFixFile;
    private static readonly IBrush BackgroundColor = new SolidColorBrush(Color.Parse("#0F121B"));
    private static readonly IBrush SidebarColor = new SolidColorBrush(Color.Parse("#181C29"));
    private static readonly IBrush CardColor = new SolidColorBrush(Color.Parse("#1C2231"));
    private static readonly IBrush OutlineColor = new SolidColorBrush(Color.Parse("#353B4E"));
    private static readonly IBrush AccentColor = new SolidColorBrush(Color.Parse("#9C8BFF"));
    private static readonly IBrush AccentSubtle = new SolidColorBrush(Color.Parse("#302B4B"));
    private static readonly IBrush MutedColor = new SolidColorBrush(Color.Parse("#A7AEC0"));
    private static readonly IBrush WhiteColor = new SolidColorBrush(Color.Parse("#F1F2FA"));
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(22, 9), FontSize = 12, Foreground = MutedColor };
    private readonly Dictionary<string, Button> _navigation = new(StringComparer.Ordinal);
    private string? _configuredSteamRoot;
    private string? _steamRoot;
    private string? _startupWarning;
    private TextBlock? _currentAccountLabel;
    private Button? _signOutButton;

    public MainWindow()
    {
        _sources = new ManifestSourceClient(_account);
        _fixes = new FixesClient(_account);
        _account.StateChanged += UpdateAccountDisplay;
        Closed += (_, _) => { ClearPendingFixFile(); _fixes.Dispose(); _sources.Dispose(); _account.Dispose(); };
        Title = "LuaTools Linux";
        Background = BackgroundColor;
        Width = 1240; Height = 780; MinWidth = 760; MinHeight = 490;
        _configuredSteamRoot = LocalSettings.ReadSteamPath(out _startupWarning);
        ResolveSteamRoot();

        var shell = new Grid { ColumnDefinitions = new ColumnDefinitions("220,*"), RowDefinitions = new RowDefinitions("*,Auto") };
        var menu = new StackPanel { Spacing = 6, Margin = new Thickness(16, 24, 16, 18) };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 11, Margin = new Thickness(4, 0, 0, 24) };
        brand.Children.Add(new Border { Width = 40, Height = 40, Background = AccentSubtle, CornerRadius = new CornerRadius(11),
            Child = new TextBlock { Text = "L", Foreground = AccentColor, FontSize = 24, FontWeight = FontWeight.Bold,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
        var brandText = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        brandText.Children.Add(new TextBlock { Text = "LuaTools", FontSize = 20, FontWeight = FontWeight.Bold, Foreground = WhiteColor });
        brandText.Children.Add(new TextBlock { Text = "LINUX EDITION", FontSize = 10, Foreground = MutedColor });
        brand.Children.Add(brandText);
        menu.Children.Add(brand);
        menu.Children.Add(new TextBlock { Text = "WORKSPACE", FontSize = 11, Foreground = MutedColor, Margin = new Thickness(14, 0, 0, 8) });
        foreach (var (name, action) in new (string, Action)[]
        {
            ("Home", ShowHome), ("Add", ShowAdd), ("Manage", ShowLibrary), ("Builds", () => ShowBuilds()), ("Depots", ShowDepots),
            ("Mode", ShowMode), ("Fixes", ShowFixes), ("Downloads", ShowDownloads),
            ("Plugin", ShowPlugin), ("Settings", ShowSettings)
        })
        {
            var button = new Button { Content = name, HorizontalAlignment = HorizontalAlignment.Stretch,
                MinHeight = 41, Padding = new Thickness(15, 9), CornerRadius = new CornerRadius(9),
                Background = Brushes.Transparent, Foreground = MutedColor, BorderThickness = new Thickness(0) };
            button.Click += (_, _) =>
            {
                try { action(); HighlightNavigation(name); }
                catch (Exception ex) { AppPaths.Log(ex); _status.Text = "Could not open " + name + ": " + ex.Message; }
            };
            _navigation.Add(name, button);
            menu.Children.Add(button);
        }
        menu.Children.Add(new Border { Height = 1, Background = OutlineColor, Margin = new Thickness(5, 12) });
        menu.Children.Add(new TextBlock { Text = "STEAM · LINUX", FontSize = 11, Foreground = MutedColor, Margin = new Thickness(14, 0) });
        shell.Children.Add(new Border { Background = SidebarColor, BorderBrush = OutlineColor,
            BorderThickness = new Thickness(0, 0, 1, 0), Child = new ScrollViewer { Content = menu } });
        Grid.SetColumn(_page, 1); Grid.SetRow(_status, 1); Grid.SetColumnSpan(_status, 2);
        shell.Children.Add(_page); shell.Children.Add(_status);
        Content = shell;
        ShowHome();
        HighlightNavigation("Home");
    }

    private void HighlightNavigation(string name)
    {
        foreach (var (key, button) in _navigation)
        {
            bool selected = key == name;
            button.Background = selected ? AccentSubtle : Brushes.Transparent;
            button.Foreground = selected ? WhiteColor : MutedColor;
            button.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal;
        }
    }

    private void UpdateAccountDisplay()
    {
        if (_currentAccountLabel is not null)
            _currentAccountLabel.Text = _account.SignedIn ? "Signed in as " + (_account.Email ?? "LuaTools user") : "Not signed in.";
        if (_signOutButton is not null) _signOutButton.IsVisible = _account.SignedIn;
    }

    private Button ActionButton(string label, Action action)
    {
        var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Left,
            MinWidth = 130, MinHeight = 38, Padding = new Thickness(16, 9),
            Background = new SolidColorBrush(Color.Parse("#293043")), Foreground = WhiteColor,
            BorderBrush = OutlineColor, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9) };
        button.Click += (_, _) =>
        {
            try { action(); }
            catch (Exception ex)
            {
                AppPaths.Log(ex);
                _status.Text = $"Could not complete {label}: {ex.Message}";
            }
        };
        return button;
    }

    private Button ExternalButton(string label, Action action) => ActionButton(label, () =>
    {
        action();
        _status.Text = $"Requested: {label}. Check the Steam client or desktop for the result.";
    });

    private static TextBlock Text(string value) => new() { Text = value, TextWrapping = TextWrapping.Wrap, Foreground = WhiteColor };
    private static TextBlock Muted(string value) => new() { Text = value, TextWrapping = TextWrapping.Wrap, Foreground = MutedColor, FontSize = 13 };
    private static StackPanel Section(StackPanel panel, string heading, string? description = null)
    {
        var content = new StackPanel { Spacing = 13 };
        content.Children.Add(new TextBlock { Text = heading, FontWeight = FontWeight.SemiBold, FontSize = 19, Foreground = WhiteColor });
        if (description is not null) content.Children.Add(Muted(description));
        panel.Children.Add(new Border { Background = CardColor, BorderBrush = OutlineColor,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
            Padding = new Thickness(24, 22), Child = content });
        return content;
    }
    private static Button Primary(string title) => new()
    {
        Content = title, MinHeight = 39, Padding = new Thickness(17, 9),
        Background = AccentColor, Foreground = new SolidColorBrush(Color.Parse("#141225")),
        CornerRadius = new CornerRadius(9), FontWeight = FontWeight.SemiBold
    };

    private StackPanel CreatePage(string title, string? subtitle = null)
    {
        ClearPendingFixFile();
        _currentAccountLabel = null;
        _signOutButton = null;
        _status.Text = "";
        var panel = new StackPanel { Margin = new Thickness(32, 28, 32, 42), Spacing = 18,
            MaxWidth = 940, HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 30, FontWeight = FontWeight.Bold, Foreground = WhiteColor });
        if (subtitle is not null) panel.Children.Add(Muted(subtitle));
        _page.Content = new ScrollViewer { Content = panel, Background = BackgroundColor };
        return panel;
    }

    private void ResolveSteamRoot()
    {
        _steamRoot = SteamLibrary.ResolveRoot(_configuredSteamRoot);
    }

    private LibrarySnapshot? Snapshot(StackPanel panel)
    {
        ResolveSteamRoot();
        if (_configuredSteamRoot is not null && _configuredSteamRoot != _steamRoot)
            panel.Children.Add(Text("Configured Steam folder is unavailable. Using automatic detection until it returns."));
        if (!SteamLibrary.IsSteamRoot(_steamRoot))
        {
            panel.Children.Add(Text("Steam installation not found. Configure it in Settings."));
            panel.Children.Add(ActionButton("Settings", ShowSettings));
            return null;
        }
        var snapshot = SteamLibrary.ReadInstalled(_steamRoot!);
        foreach (var warning in snapshot.Warnings) panel.Children.Add(Text(warning));
        return snapshot;
    }

    private void ShowHome()
    {
        ResolveSteamRoot();
        var panel = CreatePage("Welcome to LuaTools Linux", "Your Steam library, imported files and tools at a glance.");
        var connection = Section(panel, "Steam connection", "Detected installation and library status.");
        connection.Children.Add(Text(SteamLibrary.IsSteamRoot(_steamRoot) ?
            _steamRoot! : "Steam installation not detected."));
        if (_startupWarning is not null) connection.Children.Add(Muted(_startupWarning));
        var snapshot = Snapshot(connection);
        if (snapshot is not null)
        {
            var metrics = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 22 };
            metrics.Children.Add(Text($"{snapshot.Games.Count(g => g.IsInstalled)} installed games"));
            metrics.Children.Add(Text($"{snapshot.Games.Count(g => g.HasPendingDownload)} pending downloads"));
            connection.Children.Add(metrics);
            if (snapshot.Games.Count == 0)
                connection.Children.Add(Muted("No local game manifests found. Games not installed are listed in Steam."));
        }
        connection.Children.Add(ActionButton("Refresh library", ShowHome));
        var actions = Section(panel, "Quick actions", "Choose what to manage.");
        var first = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        first.Children.Add(ActionButton("Import Lua / manifest", ShowAdd));
        first.Children.Add(ActionButton("Manage games", ShowLibrary));
        actions.Children.Add(first);
        var second = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        second.Children.Add(ActionButton("Saved builds", () => ShowBuilds()));
        second.Children.Add(ActionButton("Settings", ShowSettings));
        actions.Children.Add(second);
        actions.Children.Add(ExternalButton("Open Steam library", () => SteamActions.OpenClient("library")));
    }

    private void ShowAdd()
    {
        ResolveSteamRoot();
        var panel = CreatePage("Add", "Import Lua scripts, depot manifests or archive packages into the detected Steam directory.");
        var input = new TextBox { Watermark = "App ID or Steam store link (optional for named imports)" };
        var autoUpdate = new CheckBox { Content = "Auto-update apps (disable manifest pinning for default Lua files)", IsChecked = ImportPreferences.ReadAutoUpdate() };
        var feedback = Text("");
        var game = Section(panel, "Game selection", "Enter an app ID or Steam store link to identify a specific game.");
        game.Children.Add(input);
        game.Children.Add(autoUpdate);
        var fastFetch = new CheckBox { Content = "Fast fetch: download the first available source after checking", IsChecked = ImportPreferences.ReadFastFetch() };
        fastFetch.IsCheckedChanged += (_, _) =>
        {
            try { ImportPreferences.SaveFastFetch(fastFetch.IsChecked == true); }
            catch (Exception ex) { AppPaths.Log(ex); _status.Text = ex.Message; }
        };
        game.Children.Add(fastFetch);
        var import = Primary("Select .lua, .manifest or .zip files");
        import.Click += async (_, _) =>
        {
            import.IsEnabled = false;
            try
            {
                ResolveSteamRoot();
                if (!SteamLibrary.IsSteamRoot(_steamRoot))
                    throw new InvalidOperationException("Set a valid Steam installation directory first.");
                var rawId = input.Text?.Trim();
                var appId = string.IsNullOrEmpty(rawId) ? null : SteamActions.ParseAppId(rawId);
                if (!string.IsNullOrEmpty(rawId) && appId is null)
                    throw new ArgumentException("Enter a valid app ID or Steam link.");
                var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    AllowMultiple = true,
                    Title = "Import LuaTools files",
                    FileTypeFilter =
                    [
                        new FilePickerFileType("LuaTools artifacts") { Patterns = ["*.lua", "*.manifest", "*.zip"] }
                    ]
                });
                var files = picked.Select(f => f.TryGetLocalPath()).Where(s => s is not null).Select(s => s!).ToArray();
                if (files.Length == 0) return;
                var automatic = autoUpdate.IsChecked == true;
                var importer = new ArtifactImporter(_steamRoot!, automatic, new BuildStore(_steamRoot!));
                var reports = await Task.Run(() => files.Select(f => importer.Import(f, appId)).ToArray());
                feedback.Text = string.Join("\n", reports.Select(report =>
                    $"{Path.GetFileName(report.Source)}: {(report.Success ? "Imported" : "Incomplete")}, " +
                    $"Lua: {report.LuaInstalled}, manifests: {report.Manifests}" +
                    (report.Errors.Count == 0 ? "" : "\n" + string.Join("\n", report.Errors))));
                if (reports.Any(r => r.LuaInstalled))
                    feedback.Text += "\nFiles were written to Steam. Activation depends on a compatible Linux integration.";
            }
            catch (Exception ex)
            {
                AppPaths.Log(ex);
                feedback.Text = "Import failed: " + ex.Message;
            }
            finally { import.IsEnabled = true; }
        };
        var local = Section(panel, "Import from a file", "Files are validated before they are written into your Steam directory.");
        local.Children.Add(import);
        local.Children.Add(feedback);

        var online = Section(panel, "Online manifest sources", "Check available providers and import a selected package.");
        var sourceList = new StackPanel { Spacing = 8 };
        var sourceStatus = Text("");
        var checkButton = new Button { Content = "Check available sources" };
        online.Children.Add(checkButton);
        online.Children.Add(sourceList);
        online.Children.Add(sourceStatus);
        async Task DownloadSource(string id, string name)
        {
            string? staged = null;
            try
            {
                if (!_account.SignedIn)
                    throw new InvalidOperationException("Sign in under Settings to download manifest sources.");
                ResolveSteamRoot();
                if (!SteamLibrary.IsSteamRoot(_steamRoot))
                    throw new InvalidOperationException("Steam installation not found.");
                sourceStatus.Text = "Downloading from " + name + "...";
                staged = await _sources.DownloadAsync(id, name);
                var importer = new ArtifactImporter(_steamRoot!, autoUpdate.IsChecked == true, new BuildStore(_steamRoot!));
                var report = await Task.Run(() => importer.Import(staged, id));
                if (!report.Success)
                    throw new InvalidDataException(report.Errors.Count == 0 ? "The package contained no valid artifacts." :
                        string.Join("; ", report.Errors));
                sourceStatus.Text = $"Imported from {name}: Lua {report.LuaInstalled}, manifests {report.Manifests}. Activation depends on Linux Steam integration.";
            }
            catch (Exception ex)
            {
                AppPaths.Log(ex);
                sourceStatus.Text = "Manifest download/import failed: " + ex.Message;
            }
            finally
            {
                if (staged is not null)
                {
                    try { File.Delete(staged); }
                    catch (IOException ex) { AppPaths.Log(ex); }
                }
            }
        }
        checkButton.Click += async (_, _) =>
        {
            checkButton.IsEnabled = false;
            sourceList.Children.Clear();
            try
            {
                var id = SteamActions.ParseAppId(input.Text) ?? throw new ArgumentException("Enter a valid app ID or Steam URL.");
                sourceStatus.Text = "Checking manifest sources...";
                var sources = await _sources.CheckSourcesAsync(id);
                sourceStatus.Text = sources.Count == 0 ? "No providers reported availability." :
                    $"Found {sources.Count} source status entries.";
                foreach (var (name, state) in sources.OrderBy(p => p.Key))
                {
                    var row = new StackPanel { Spacing = 4 };
                    row.Children.Add(Text($"{name}: {state}"));
                    if (state.Equals("available", StringComparison.OrdinalIgnoreCase))
                    {
                        var fetch = new Button { Content = "Download and import from " + name };
                        fetch.Click += async (_, _) =>
                        {
                            fetch.IsEnabled = false;
                            try { await DownloadSource(id, name); }
                            finally { fetch.IsEnabled = true; }
                        };
                        row.Children.Add(fetch);
                    }
                    sourceList.Children.Add(row);
                }
                if (fastFetch.IsChecked == true)
                {
                    var first = sources.OrderBy(s => s.Key).FirstOrDefault(s =>
                        s.Value.Equals("available", StringComparison.OrdinalIgnoreCase));
                    if (first.Key is not null) await DownloadSource(id, first.Key);
                    else sourceStatus.Text = "No available manifest provider for fast fetch.";
                }
            }
            catch (Exception ex)
            {
                AppPaths.Log(ex);
                sourceStatus.Text = "Could not check sources: " + ex.Message;
            }
            finally { checkButton.IsEnabled = true; }
        };
        var steamActions = Section(panel, "Steam actions");
        steamActions.Children.Add(ExternalButton("View official store page", () =>
            SteamActions.OpenStore(SteamActions.ParseAppId(input.Text) ?? throw new ArgumentException("Enter an app ID."))));
        steamActions.Children.Add(ExternalButton("Install through Steam", () =>
            SteamActions.OpenClient("install", SteamActions.ParseAppId(input.Text) ?? throw new ArgumentException("Enter an app ID."))));
        steamActions.Children.Add(ActionButton("Manage imported Lua", () => ShowBuilds()));
    }

    private void ShowLibrary() => ShowGames(false);

    private void ClearPendingFixFile()
    {
        var path = _pendingFixFile;
        _pendingFixFile = null;
        if (path is null) return;
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppPaths.Log(ex); }
    }

    private void ShowFixes()
    {
        ResolveSteamRoot();
        var panel = CreatePage("Fixes", "Manage manifest packages and reversible fix archives for Steam games.");
        if (!SteamLibrary.IsSteamRoot(_steamRoot))
        {
            panel.Children.Add(Text("Configure the Steam installation first."));
            panel.Children.Add(ActionButton("Settings", ShowSettings));
            return;
        }
        var app = new TextBox { Watermark = "Steam app ID", Width = 240 };
        panel.Children.Add(app);
        var info = Text("");
        panel.Children.Add(info);
        var fixId = new TextBox { Watermark = "Local fix identifier", Text = "local-fix", Width = 320 };
        panel.Children.Add(fixId);

        var importManifest = new Button { Content = "Import pinned Lua / manifest package (.lua, .manifest, .zip)" };
        importManifest.Click += async (_, _) =>
        {
            importManifest.IsEnabled = false;
            try
            {
                string id = SteamActions.ParseAppId(app.Text) ?? throw new ArgumentException("Enter an app ID.");
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Select pinned manifest package",
                    AllowMultiple = false,
                    FileTypeFilter = [new FilePickerFileType("Lua / depot manifest") { Patterns = ["*.lua", "*.manifest", "*.zip"] }]
                });
                string? path = files.FirstOrDefault()?.TryGetLocalPath();
                if (path is null) return;
                var importer = new ArtifactImporter(_steamRoot!, true, new BuildStore(_steamRoot!));
                var report = await Task.Run(() => importer.Import(path, id, forceLocked: true));
                info.Text = report.Success ?
                    $"Pinned manifest imported: Lua {report.LuaInstalled}, depot manifests {report.Manifests}." :
                    "Manifest import failed: " + string.Join("; ", report.Errors);
            }
            catch (Exception ex) { AppPaths.Log(ex); info.Text = ex.Message; }
            finally { importManifest.IsEnabled = true; }
        };
        panel.Children.Add(importManifest);

        var importFix = new Button { Content = "Select local game fix (.zip)" };
        importFix.Click += async (_, _) =>
        {
            importFix.IsEnabled = false;
            try
            {
                string id = SteamActions.ParseAppId(app.Text) ?? throw new ArgumentException("Enter an app ID.");
                var label = fixId.Text?.Trim();
                if (string.IsNullOrEmpty(label)) throw new ArgumentException("Enter the fix identifier.");
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Select game fix archive",
                    AllowMultiple = false,
                    FileTypeFilter = [new FilePickerFileType("Fix ZIP") { Patterns = ["*.zip"] }]
                });
                var path = files.FirstOrDefault()?.TryGetLocalPath();
                if (path is null) return;
                ShowFixConfirmation(id, label, path, false);
            }
            catch (Exception ex) { AppPaths.Log(ex); info.Text = "Could not open fix: " + ex.Message; }
            finally { importFix.IsEnabled = true; }
        };
        panel.Children.Add(importFix);
        panel.Children.Add(ActionButton("Revert local / downloaded fix", () =>
        {
            string id = SteamActions.ParseAppId(app.Text) ?? throw new ArgumentException("Enter an app ID.");
            string label = fixId.Text?.Trim() ?? "";
            ShowRevertConfirmation(id, label);
        }));

        panel.Children.Add(new TextBlock { Text = "Online fix catalog", FontSize = 20, FontWeight = FontWeight.Bold });
        panel.Children.Add(ActionButton("Find fixes for app ID", () =>
        {
            string id = SteamActions.ParseAppId(app.Text) ?? throw new ArgumentException("Enter an app ID.");
            _ = ShowFixDetailsAsync(id);
        }));
        var query = new TextBox { Watermark = "Filter game name or app ID" };
        var rows = new StackPanel { Spacing = 4 };
        var catalogStatus = Text("");
        var catalogButton = new Button { Content = "Browse online fix catalog" };
        panel.Children.Add(catalogButton);
        panel.Children.Add(query);
        panel.Children.Add(rows);
        panel.Children.Add(catalogStatus);
        IReadOnlyList<FixGame> games = [];
        void RenderCatalog()
        {
            rows.Children.Clear();
            string needle = query.Text?.Trim() ?? "";
            var matches = games.Where(g => g.Name.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                g.AppId.Contains(needle, StringComparison.Ordinal)).ToArray();
            foreach (var game in matches.Take(120))
                rows.Children.Add(ActionButton($"{game.Name} ({game.AppId}) · {game.FixCount} fixes",
                    () => _ = ShowFixDetailsAsync(game.AppId)));
            catalogStatus.Text = $"Showing {Math.Min(120, matches.Length)} of {matches.Length} matching games.";
        }
        query.TextChanged += (_, _) => RenderCatalog();
        catalogButton.Click += async (_, _) =>
        {
            catalogButton.IsEnabled = false;
            try
            {
                catalogStatus.Text = "Loading fix catalog...";
                games = await _fixes.GetCatalogAsync();
                RenderCatalog();
            }
            catch (Exception ex) { AppPaths.Log(ex); catalogStatus.Text = "Catalog unavailable: " + ex.Message; }
            finally { catalogButton.IsEnabled = true; }
        };
        var snapshot = Snapshot(panel);
        if (snapshot is not null)
        {
            panel.Children.Add(new TextBlock { Text = "Installed games", FontSize = 20, FontWeight = FontWeight.Bold });
            foreach (var game in snapshot.Games.Where(g => g.IsInstalled))
                panel.Children.Add(ActionButton($"{game.Name} ({game.AppId})",
                    () => _ = ShowFixDetailsAsync(game.AppId)));
        }
    }

    private async Task ShowFixDetailsAsync(string appId)
    {
        var panel = CreatePage("Fixes", "Fetching catalog entries for app " + appId + "...");
        var status = Text("");
        panel.Children.Add(status);
        try
        {
            var detail = await _fixes.GetFixesAsync(appId);
            panel = CreatePage("Fixes", detail is null ? "No fixes listed for app " + appId :
                $"{detail.Name} ({appId})");
            if (detail is null || detail.Fixes.Count == 0)
            {
                panel.Children.Add(Text("No fixes available for this game."));
                panel.Children.Add(ActionButton("Back to Fixes", ShowFixes));
                return;
            }
            var installer = new GameFixInstaller(_steamRoot!);
            foreach (var fix in detail.Fixes)
            {
                var row = new StackPanel { Spacing = 6 };
                row.Children.Add(new TextBlock { Text = fix.Title, FontSize = 18, FontWeight = FontWeight.SemiBold });
                if (!string.IsNullOrWhiteSpace(fix.Description)) row.Children.Add(Text(fix.Description));
                var result = Text("");
                row.Children.Add(result);
                if (fix.HasManifest)
                {
                    var manifest = new Button { Content = "Download and install pinned manifest" };
                    manifest.Click += async (_, _) =>
                    {
                        manifest.IsEnabled = false;
                        string? staged = null;
                        try
                        {
                            result.Text = "Downloading pinned manifest...";
                            staged = await _fixes.DownloadAsync(fix.Id, "manifest");
                            var importer = new ArtifactImporter(_steamRoot!, true, new BuildStore(_steamRoot!));
                            var imported = await Task.Run(() => importer.Import(staged, appId, forceLocked: true));
                            result.Text = imported.Success
                                ? $"Pinned Lua installed: {imported.LuaInstalled}; depot manifests: {imported.Manifests}."
                                : "Manifest import failed: " + string.Join("; ", imported.Errors);
                        }
                        catch (Exception ex) { AppPaths.Log(ex); result.Text = "Manifest error: " + ex.Message; }
                        finally
                        {
                            if (staged is not null)
                            {
                                try { File.Delete(staged); }
                                catch (IOException ex) { AppPaths.Log(ex); }
                            }
                            manifest.IsEnabled = true;
                        }
                    };
                    row.Children.Add(manifest);
                }
                if (fix.HasFix)
                {
                    if (installer.IsApplied(appId, fix.Id))
                        row.Children.Add(ActionButton("Revert applied fix", () => ShowRevertConfirmation(appId, fix.Id)));
                    else
                    {
                        var apply = new Button { Content = "Download fix and review files" };
                        apply.Click += async (_, _) =>
                        {
                            apply.IsEnabled = false;
                            string? staged = null;
                            try
                            {
                                if (!SteamLibrary.ReadInstalled(_steamRoot!).Games.Any(g => g.AppId == appId && g.IsInstalled))
                                    throw new DirectoryNotFoundException("Install this game in Steam before downloading a fix.");
                                result.Text = "Downloading fix archive...";
                                staged = await _fixes.DownloadAsync(fix.Id, "fix");
                                ShowFixConfirmation(appId, fix.Id, staged, true);
                                staged = null;
                            }
                            catch (Exception ex) { AppPaths.Log(ex); result.Text = "Fix error: " + ex.Message; }
                            finally
                            {
                                if (staged is not null)
                                {
                                    try { File.Delete(staged); }
                                    catch (IOException ex) { AppPaths.Log(ex); }
                                }
                                apply.IsEnabled = true;
                            }
                        };
                        row.Children.Add(apply);
                    }
                }
                panel.Children.Add(new Border { Padding = new Thickness(12), BorderBrush = Brushes.DimGray,
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = row });
            }
            panel.Children.Add(ActionButton("Back to Fixes", ShowFixes));
        }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            status.Text = "Could not load fixes: " + ex.Message;
            panel.Children.Add(ActionButton("Back to Fixes", ShowFixes));
        }
    }

    private void ShowFixConfirmation(string appId, string fixId, string file, bool temporary)
    {
        var installer = new GameFixInstaller(_steamRoot!);
        var preview = installer.Preview(appId, fixId, file);
        var panel = CreatePage("Confirm fix installation", $"Steam app {appId} · {fixId}");
        if (temporary) _pendingFixFile = file;
        panel.Children.Add(Text($"Target: {preview.GamePath}\nNew files: {preview.Added}\nFiles to overwrite: {preview.Modified}\nTotal archive data: {SteamActions.FormatSize((ulong)preview.TotalBytes)}"));
        panel.Children.Add(Text("Existing files are backed up before being replaced. You can revert this fix from the Fixes page."));
        var result = Text("");
        var confirm = new Button { Content = "Apply fix to installed game", HorizontalAlignment = HorizontalAlignment.Stretch };
        confirm.Click += async (_, _) =>
        {
            confirm.IsEnabled = false;
            try
            {
                result.Text = "Applying fix and saving backups...";
                var outcome = await Task.Run(() => installer.Apply(appId, fixId, file));
                var page = CreatePage(outcome.Success ? "Fix installed" : "Fix failed", outcome.Message);
                page.Children.Add(ActionButton("Back to Fixes", ShowFixes));
            }
            catch (Exception ex) { AppPaths.Log(ex); result.Text = "Fix failed: " + ex.Message; }
            finally { confirm.IsEnabled = true; }
        };
        panel.Children.Add(confirm);
        panel.Children.Add(ActionButton("Cancel", ShowFixes));
        panel.Children.Add(result);
    }

    private void ShowRevertConfirmation(string appId, string fixId)
    {
        var panel = CreatePage("Confirm fix reversal", $"App {appId}, fix {fixId}");
        panel.Children.Add(Text("Reverting restores original files from the recorded backups and deletes files created by this fix only if their hashes still match."));
        panel.Children.Add(ActionButton("Revert fix", () =>
        {
            var result = new GameFixInstaller(_steamRoot!).Revert(appId, fixId);
            var next = CreatePage(result.Success ? "Fix reverted" : "Revert failed", result.Message);
            next.Children.Add(ActionButton("Back to Fixes", ShowFixes));
        }));
        panel.Children.Add(ActionButton("Cancel", ShowFixes));
    }

    private void ShowGames(bool repairs)
    {
        var panel = CreatePage(repairs ? "Fixes" : "Manage", repairs
            ? "Use Steam's built-in integrity verification for installed games."
            : "Search locally installed games and manage them through Steam.");
        panel.Children.Add(ActionButton("Refresh", () => ShowGames(repairs)));
        var snapshot = Snapshot(panel);
        if (snapshot is null) return;
        var search = new TextBox { Watermark = "Search game name or app ID" };
        var results = new StackPanel { Spacing = 8 };
        void Render()
        {
            string term = search.Text?.Trim() ?? "";
            results.Children.Clear();
            foreach (var game in snapshot.Games.Where(g => (!repairs || g.IsInstalled) &&
                (g.Name.Contains(term, StringComparison.OrdinalIgnoreCase) || g.AppId.Contains(term, StringComparison.Ordinal))))
            {
                var row = new StackPanel { Spacing = 4 };
                row.Children.Add(new TextBlock { Text = game.Name, FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
                row.Children.Add(Text($"App ID: {game.AppId} · Build: {game.BuildId} · {SteamActions.FormatSize(game.Size)} · {(game.IsInstalled ? "Local folder present" : "Not installed or incomplete")}"));
                if (repairs)
                    row.Children.Add(ExternalButton("Verify files in Steam", () => SteamActions.OpenClient("validate", game.AppId)));
                else row.Children.Add(ActionButton("Details", () => ShowDetails(game)));
                results.Children.Add(new Border { Padding = new Thickness(12), BorderBrush = Brushes.DimGray, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = row });
            }
            if (results.Children.Count == 0) results.Children.Add(Text("No matching entries."));
        }
        search.TextChanged += (_, _) => Render();
        panel.Children.Add(search); panel.Children.Add(results); Render();
        if (!repairs)
        {
            var store = new BuildStore(_steamRoot!);
            var installed = store.LiveApps().Distinct().OrderBy(x => x).ToArray();
            panel.Children.Add(new TextBlock { Text = $"Imported Lua files ({installed.Length})", FontSize = 20, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 14, 0, 0) });
            foreach (var id in installed)
                panel.Children.Add(ActionButton("App " + id + " · manage Lua", () => ShowBuilds(id)));
        }
    }

    private void ShowDetails(InstalledGame game)
    {
        var panel = CreatePage(game.Name);
        panel.Children.Add(Text($"App ID: {game.AppId}\nBuild: {game.BuildId}\nSize: {SteamActions.FormatSize(game.Size)}\nLibrary: {game.LibraryPath}\nSteam state flags: {game.StateFlags}"));
        panel.Children.Add(ExternalButton("Open store page", () => SteamActions.OpenStore(game.AppId)));
        if (game.IsInstalled)
        {
            panel.Children.Add(ExternalButton("Play via Steam", () => SteamActions.OpenClient("run", game.AppId)));
            panel.Children.Add(ExternalButton("Open local game folder", () => SteamActions.OpenFolder(game.InstallPath!)));
            panel.Children.Add(ExternalButton("Verify files", () => SteamActions.OpenClient("validate", game.AppId)));
            panel.Children.Add(ActionButton("Installed depot details", () => ShowDepotDetails(game)));
        }
        else panel.Children.Add(ExternalButton("Install via Steam", () => SteamActions.OpenClient("install", game.AppId)));
        panel.Children.Add(ActionButton("Saved Lua builds", () => ShowBuilds(game.AppId)));
        panel.Children.Add(ActionButton("Back to Manage", ShowLibrary));
    }

    private void ShowBuilds(string? selectedAppId = null)
    {
        ResolveSteamRoot();
        var panel = CreatePage("Builds", "Inspect imported Lua builds and restore a saved version.");
        if (!SteamLibrary.IsSteamRoot(_steamRoot))
        {
            panel.Children.Add(ActionButton("Configure Steam", ShowSettings));
            return;
        }
        var store = new BuildStore(_steamRoot!);
        var input = new TextBox { Watermark = "App ID", Text = selectedAppId ?? "" };
        panel.Children.Add(input);
        panel.Children.Add(ActionButton("Load builds", () =>
        {
            if (!SteamLibrary.IsAppId(input.Text?.Trim()))
                throw new ArgumentException("Enter a valid app ID.");
            ShowBuilds(input.Text!.Trim());
        }));
        var apps = store.LiveApps().Concat(store.Apps()).Distinct().OrderBy(x => x).ToArray();
        if (selectedAppId is null)
        {
            foreach (var app in apps)
                panel.Children.Add(ActionButton("App " + app, () => ShowBuilds(app)));
            if (apps.Length == 0) panel.Children.Add(Text("No imported Lua builds found."));
            return;
        }

        string? active = store.ActiveHash(selectedAppId);
        panel.Children.Add(Text(active is null ? "No active Lua file." : "Active hash: " + active[..16]));
        var livePath = Path.Combine(_steamRoot!, "config", "stplug-in", selectedAppId + ".lua");
        if (File.Exists(livePath))
        {
            panel.Children.Add(ExternalButton("Open installed Lua folder", () =>
                SteamActions.OpenFolder(Path.GetDirectoryName(livePath)!)));
            panel.Children.Add(ActionButton("Remove live Lua (keeps backup)", () =>
            {
                var confirmation = CreatePage("Remove imported Lua?");
                confirmation.Children.Add(Text("App " + selectedAppId + " will be backed up before its live Lua is removed."));
                confirmation.Children.Add(ActionButton("Confirm removal", () =>
                {
                    store.RemoveLive(selectedAppId);
                    ShowBuilds(selectedAppId);
                }));
                confirmation.Children.Add(ActionButton("Cancel", () => ShowBuilds(selectedAppId)));
            }));
        }
        foreach (var variant in store.List(selectedAppId))
        {
            var row = new StackPanel { Spacing = 4 };
            row.Children.Add(Text($"{(variant.Hash == active ? "Active · " : "")}{(variant.BuildId is null ? "Default / saved" : "Build " + variant.BuildId)} · {variant.SavedAt.LocalDateTime:g} · {variant.Hash[..12]}"));
            if (variant.Hash != active)
                row.Children.Add(ActionButton("Activate saved build", () =>
                {
                    store.Activate(selectedAppId, variant.Hash);
                    ShowBuilds(selectedAppId);
                }));
            panel.Children.Add(new Border { Padding = new Thickness(12), BorderBrush = Brushes.DimGray, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = row });
        }
        panel.Children.Add(ActionButton("Back to all builds", () => ShowBuilds()));
    }

    private void ShowDepots()
    {
        var panel = CreatePage("Depots", "Read locally installed depot metadata from Steam app manifests.");
        var snapshot = Snapshot(panel);
        if (snapshot is null) return;
        foreach (var game in snapshot.Games.Where(g => g.Depots.Count > 0))
            panel.Children.Add(ActionButton($"{game.Name} ({game.Depots.Count} depots)", () => ShowDepotDetails(game)));
        if (!snapshot.Games.Any(g => g.Depots.Count > 0)) panel.Children.Add(Text("No installed depot metadata found."));
    }

    private void ShowDepotDetails(InstalledGame game)
    {
        var panel = CreatePage(game.Name + " · Depots");
        foreach (var depot in game.Depots)
            panel.Children.Add(Text($"Depot {depot.Id} · Manifest {depot.Manifest} · {SteamActions.FormatSize(depot.Size)}"));
        if (game.Depots.Count == 0) panel.Children.Add(Text("No installed depot records."));
        panel.Children.Add(ActionButton("Back to Depots", ShowDepots));
    }

    private void ShowDownloads()
    {
        var panel = CreatePage("Downloads", "Last recorded byte counts from local manifests; Steam's Downloads screen is authoritative.");
        panel.Children.Add(ExternalButton("Open Steam Downloads", () => SteamActions.OpenClient("downloads")));
        panel.Children.Add(ActionButton("Refresh local snapshot", ShowDownloads));
        var snapshot = Snapshot(panel);
        if (snapshot is null) return;
        var pending = snapshot.Games.Where(g => g.HasPendingDownload).ToArray();
        foreach (var game in pending)
        {
            panel.Children.Add(Text($"{game.Name}: {SteamActions.FormatSize(game.Downloaded)} / {SteamActions.FormatSize(game.DownloadTotal)}"));
            panel.Children.Add(new ProgressBar { Minimum = 0, Maximum = 100, Value = Math.Clamp(100.0 * game.Downloaded / game.DownloadTotal, 0, 100), Height = 8 });
        }
        if (pending.Length == 0) panel.Children.Add(Text("No outstanding download bytes in local manifests."));
    }

    private void ShowMode()
    {
        ResolveSteamRoot();
        var panel = CreatePage("Mode", "Linux runtime integration and Steam compatibility configuration.");
        panel.Children.Add(ExternalButton("Open Steam settings", () => SteamActions.OpenClient("settings")));
        panel.Children.Add(ExternalButton("Open Steam library", () => SteamActions.OpenClient("library")));
        if (!SteamLibrary.IsSteamRoot(_steamRoot)) return;
        RenderIntegrations(panel);
        var syncStatus = Text("");
        panel.Children.Add(new TextBlock { Text = "SteamFlipper depot keys", FontSize = 20, FontWeight = FontWeight.Bold });
        panel.Children.Add(Text("For SteamFlipper integrations, depot decryption keys in Lua may also need to be present in Steam config.vdf. Steam must be closed before writing."));
        panel.Children.Add(ActionButton("Preview key sync", () =>
        {
            var report = DepotKeySync.Sync(_steamRoot!, true);
            syncStatus.Text = report.Success ? $"{report.Added} keys would be added, {report.AlreadyPresent} already present." :
                report.Error;
        }));
        panel.Children.Add(ActionButton("Sync keys to Steam config.vdf", () =>
        {
            if (IntegrationProbe.SteamRunning())
            {
                syncStatus.Text = "Close Steam before applying depot keys.";
                return;
            }
            var report = DepotKeySync.Sync(_steamRoot!, false);
            syncStatus.Text = report.Success
                ? $"{report.Added} keys added, {report.AlreadyPresent} already present." +
                    (report.Backup is null ? "" : " Backup: " + report.Backup)
                : report.Error;
        }));
        panel.Children.Add(syncStatus);
    }

    private void RenderIntegrations(StackPanel panel)
    {
        if (_steamRoot is null) return;
        panel.Children.Add(new TextBlock { Text = "Detected Linux components", FontSize = 20, FontWeight = FontWeight.Bold });
        foreach (var item in IntegrationProbe.Check(_steamRoot))
            panel.Children.Add(Text($"{item.Name}: {(item.Installed ? "Files detected" : "Not detected")} · {item.Path}"));
        panel.Children.Add(Text("A component's files being present does not prove Steam has loaded it."));
    }

    private void ShowPlugin()
    {
        ResolveSteamRoot();
        var panel = CreatePage("Plugin", "Linux Steam integration status. Windows DLLs and Steam's native Linux runtime are different systems.");
        if (SteamLibrary.IsSteamRoot(_steamRoot))
            RenderIntegrations(panel);
        else panel.Children.Add(Text("Configure Steam before checking installed components."));
        panel.Children.Add(ExternalButton("Project releases", SteamActions.OpenReleases));
    }

    private void ShowSettings()
    {
        ResolveSteamRoot();
        var panel = CreatePage("Settings", "Manage your account, import behavior and Steam installation.");
        var account = Section(panel, "LuaTools account", "Connect your Discord account for authenticated downloads.");
        var accountStatus = Text(_account.SignedIn ? "Signed in as " + (_account.Email ?? "LuaTools user") : "Not signed in");
        accountStatus.FontWeight = FontWeight.SemiBold;
        account.Children.Add(new Border { Background = AccentSubtle, CornerRadius = new CornerRadius(9),
            Padding = new Thickness(14, 11), Child = accountStatus });
        _currentAccountLabel = accountStatus;
        if (_account.PersistenceWarning is not null) account.Children.Add(Muted(_account.PersistenceWarning));
        account.Children.Add(Muted("Use the code from the LuaTools Discord /login command, or continue in your browser."));
        var botCode = new TextBox { Watermark = "Discord login code", MaxWidth = 440,
            HorizontalAlignment = HorizontalAlignment.Left, MinHeight = 41 };
        account.Children.Add(botCode);
        var loginButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var codeButton = Primary("Sign in with code");
        codeButton.Click += async (_, _) =>
        {
            codeButton.IsEnabled = false;
            try
            {
                accountStatus.Text = "Signing in...";
                await _account.SignInWithCodeAsync(botCode.Text ?? "");
                botCode.Text = "";
                accountStatus.Text = "Signed in as " + (_account.Email ?? "LuaTools user");
            }
            catch (Exception ex) { AppPaths.Log(ex); accountStatus.Text = "Sign-in failed: " + ex.Message; }
            finally { codeButton.IsEnabled = true; }
        };
        loginButtons.Children.Add(codeButton);
        var discordButton = Primary("Continue with Discord");
        discordButton.Click += async (_, _) =>
        {
            discordButton.IsEnabled = false;
            try
            {
                accountStatus.Text = "Complete sign-in in your browser...";
                await _account.SignInWithDiscordAsync();
                accountStatus.Text = "Signed in as " + (_account.Email ?? "LuaTools user");
            }
            catch (Exception ex) { AppPaths.Log(ex); accountStatus.Text = "Discord sign-in failed: " + ex.Message; }
            finally { discordButton.IsEnabled = true; }
        };
        loginButtons.Children.Add(discordButton);
        account.Children.Add(loginButtons);
        var signOut = ActionButton("Sign out", () => { _account.SignOut(); accountStatus.Text = "Signed out."; });
        signOut.IsVisible = _account.SignedIn;
        _signOutButton = signOut;
        account.Children.Add(signOut);

        var imports = Section(panel, "Import preferences", "Configure how game manifests and Lua files are handled.");
        var autoUpdate = new CheckBox { Content = "Auto-update default Lua files",
            IsChecked = ImportPreferences.ReadAutoUpdate(), Foreground = WhiteColor };
        autoUpdate.IsCheckedChanged += (_, _) =>
        {
            try { ImportPreferences.SaveAutoUpdate(autoUpdate.IsChecked == true); }
            catch (Exception ex) { AppPaths.Log(ex); _status.Text = ex.Message; }
        };
        imports.Children.Add(autoUpdate);
        var fastFetch = new CheckBox { Content = "Fast fetch: use the first available source",
            IsChecked = ImportPreferences.ReadFastFetch(), Foreground = WhiteColor };
        fastFetch.IsCheckedChanged += (_, _) =>
        {
            try { ImportPreferences.SaveFastFetch(fastFetch.IsChecked == true); }
            catch (Exception ex) { AppPaths.Log(ex); _status.Text = ex.Message; }
        };
        imports.Children.Add(fastFetch);

        var steam = Section(panel, "Steam location", "Native Steam root, automatically detected or set manually.");
        var input = new TextBox { Text = _configuredSteamRoot ?? _steamRoot ?? "",
            Watermark = "/home/user/.local/share/Steam", MinHeight = 42 };
        var status = Text("");
        steam.Children.Add(input);
        var steamButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var browse = Primary("Browse");
        browse.Click += async (_, _) =>
        {
            try
            {
                var items = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                    { Title = "Select Steam installation", AllowMultiple = false });
                if (items.Count > 0 && items[0].TryGetLocalPath() is { } path) input.Text = path;
            }
            catch (Exception ex)
            {
                AppPaths.Log(ex);
                status.Text = "Folder picker unavailable: " + ex.Message;
            }
        };
        steamButtons.Children.Add(browse);
        steamButtons.Children.Add(ActionButton("Save location", () =>
        {
            string? path = input.Text?.Trim();
            if (!SteamLibrary.IsSteamRoot(path))
            {
                status.Text = "Invalid root: steam.sh and steamapps must exist.";
                return;
            }
            var absolutePath = Path.GetFullPath(path!);
            LocalSettings.SaveSteamPath(absolutePath);
            _configuredSteamRoot = absolutePath;
            _steamRoot = absolutePath;
            _startupWarning = null;
            input.Text = absolutePath;
            status.Text = "Steam location saved.";
        }));
        steamButtons.Children.Add(ActionButton("Auto-detect", () =>
        {
            var detected = SteamLibrary.Discover();
            if (detected is null) { status.Text = "Steam not detected."; return; }
            LocalSettings.SaveSteamPath(null);
            _configuredSteamRoot = null;
            _steamRoot = detected;
            _startupWarning = null;
            input.Text = detected;
            status.Text = "Automatic Steam detection enabled.";
        }));
        steam.Children.Add(steamButtons);
        steam.Children.Add(status);

        var advanced = Section(panel, "Advanced", "Open folders and inspect diagnostics.");
        advanced.Children.Add(ExternalButton("Open Steam folder", () => SteamActions.OpenFolder(_steamRoot ?? "")));
        advanced.Children.Add(ExternalButton("Check project releases", SteamActions.OpenReleases));
        advanced.Children.Add(Muted("Diagnostic log: " + AppPaths.LogFile));
    }

    internal void SmokeTest(string? appId = null)
    {
        var pages = new Dictionary<string, string>
        {
            ["Home"] = "Welcome to LuaTools Linux", ["Add"] = "Add", ["Manage"] = "Manage", ["Builds"] = "Builds",
            ["Depots"] = "Depots", ["Mode"] = "Mode", ["Fixes"] = "Fixes",
            ["Downloads"] = "Downloads", ["Plugin"] = "Plugin", ["Settings"] = "Settings"
        };
        foreach (var (name, expected) in pages)
        {
            _navigation[name].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            if (_page.Content is not ScrollViewer { Content: StackPanel panel } ||
                panel.Children.FirstOrDefault() is not TextBlock title || title.Text != expected ||
                !string.IsNullOrEmpty(_status.Text))
                throw new InvalidOperationException($"Navigation smoke test failed: {name}: {_status.Text}");
            Console.WriteLine($"PASS: {name} navigation");
        }
        if (appId is not null)
        {
            var id = SteamActions.ParseAppId(appId) ?? throw new ArgumentException("Invalid smoke-test app ID.");
            if (!SteamLibrary.IsSteamRoot(_steamRoot))
                throw new InvalidOperationException("Steam installation not found for app smoke test.");
            ShowBuilds(id);
            if (_page.Content is not ScrollViewer { Content: StackPanel buildsPage } ||
                buildsPage.Children.FirstOrDefault() is not TextBlock { Text: "Builds" } ||
                new BuildStore(_steamRoot!).ActiveHash(id) is null)
                throw new InvalidOperationException("Imported Lua is not visible for Steam app " + id);
            Console.WriteLine($"PASS: app {id} imported Lua visible in Builds");
            var game = SteamLibrary.ReadInstalled(_steamRoot!).Games.FirstOrDefault(g => g.AppId == id);
            Console.WriteLine(game is { IsInstalled: true }
                ? $"INFO: app {id} has an installed Steam game folder"
                : $"INFO: app {id} has no installed Steam game folder");
        }
        ShowHome();
    }
}
