using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace LuaToolsLinux;

internal sealed class MainWindow : Window
{
    private readonly ContentControl _page = new();
    private string? _steamRoot;
    private string? _startupWarning;

    public MainWindow()
    {
        Title = "LuaTools Linux";
        Width = 1000;
        Height = 660;
        MinWidth = 720;
        MinHeight = 420;

        try { _steamRoot = LocalSettings.ReadSteamPath(); }
        catch (Exception ex) { _startupWarning = $"Settings could not be read: {ex.Message}"; }
        _steamRoot ??= SteamLibrary.Discover();

        var shell = new Grid { ColumnDefinitions = new ColumnDefinitions("190,*") };
        var menu = new StackPanel { Spacing = 8, Margin = new Thickness(16) };
        menu.Children.Add(new TextBlock { Text = "LuaTools Linux", FontSize = 20, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 0, 0, 16) });
        menu.Children.Add(ActionButton("Home", ShowHome));
        menu.Children.Add(ActionButton("Library", ShowLibrary));
        menu.Children.Add(ActionButton("Settings", ShowSettings));
        menu.Children.Add(new TextBlock { Text = "Native rewrite · preview", FontSize = 12, TextWrapping = TextWrapping.Wrap, Opacity = 0.7 });
        Grid.SetColumn(menu, 0);
        Grid.SetColumn(_page, 1);
        shell.Children.Add(menu);
        shell.Children.Add(_page);
        Content = shell;
        ShowHome();
    }

    private static Button ActionButton(string label, Action action)
    {
        var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Stretch };
        button.Click += (_, _) => action();
        return button;
    }

    private static TextBlock Text(string value) => new()
    {
        Text = value, TextWrapping = TextWrapping.Wrap
    };

    private StackPanel CreatePage(string title)
    {
        var panel = new StackPanel { Margin = new Thickness(24), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 28, FontWeight = FontWeight.Bold });
        _page.Content = new ScrollViewer { Content = panel };
        return panel;
    }

    private void ShowHome()
    {
        var panel = CreatePage("Welcome to LuaTools Linux");
        bool valid = SteamLibrary.IsSteamRoot(_steamRoot);
        panel.Children.Add(Text(valid ? $"Steam detected: {_steamRoot}" : "Steam installation not found. Configure its directory in Settings."));
        if (_startupWarning is not null) panel.Children.Add(Text(_startupWarning));
        panel.Children.Add(ActionButton("Open installed library", ShowLibrary));
        panel.Children.Add(ActionButton("Configure Steam", ShowSettings));
        panel.Children.Add(Text("This preview reads local Steam library information. Other upstream features are not implemented."));
    }

    private void ShowLibrary()
    {
        var panel = CreatePage("Installed library");
        panel.Children.Add(ActionButton("Refresh", ShowLibrary));
        if (!SteamLibrary.IsSteamRoot(_steamRoot))
        {
            panel.Children.Add(Text("Configure a valid Steam installation first."));
            panel.Children.Add(ActionButton("Settings", ShowSettings));
            return;
        }

        var snapshot = SteamLibrary.ReadInstalled(_steamRoot!);
        panel.Children.Add(Text($"{snapshot.Games.Count} installed entries with local game directories"));
        foreach (var warning in snapshot.Warnings) panel.Children.Add(Text(warning));
        var search = new TextBox { Watermark = "Search by game name or app ID" };
        var results = new StackPanel { Spacing = 8 };
        void Render()
        {
            var term = search.Text?.Trim() ?? "";
            results.Children.Clear();
            foreach (var game in snapshot.Games.Where(g =>
                g.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                g.AppId.Contains(term, StringComparison.Ordinal)))
            {
                var row = new StackPanel { Spacing = 2 };
                row.Children.Add(new TextBlock { Text = game.Name, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
                row.Children.Add(new TextBlock { Text = $"App ID: {game.AppId} · {game.LibraryPath}", Opacity = 0.7, TextWrapping = TextWrapping.Wrap });
                results.Children.Add(row);
            }
            if (results.Children.Count == 0) results.Children.Add(Text("No matching installed entries."));
        }
        search.TextChanged += (_, _) => Render();
        panel.Children.Add(search);
        panel.Children.Add(results);
        Render();
    }

    private void ShowSettings()
    {
        var panel = CreatePage("Settings");
        panel.Children.Add(Text("Steam installation directory"));
        var input = new TextBox { Text = _steamRoot ?? "", Watermark = "/home/user/.local/share/Steam" };
        var status = Text("");
        panel.Children.Add(input);
        panel.Children.Add(ActionButton("Save", () =>
        {
            var path = input.Text?.Trim();
            if (!SteamLibrary.IsSteamRoot(path))
            {
                status.Text = "Invalid Steam root: steam.sh and steamapps must exist.";
                return;
            }
            try
            {
                var absolutePath = Path.GetFullPath(path!);
                LocalSettings.SaveSteamPath(absolutePath);
                _steamRoot = absolutePath;
                _startupWarning = null;
                input.Text = absolutePath;
                status.Text = "Saved.";
            }
            catch (Exception ex) { status.Text = $"Could not save settings: {ex.Message}"; }
        }));
        panel.Children.Add(ActionButton("Auto-detect", () =>
        {
            var detected = SteamLibrary.Discover();
            if (detected is null) { status.Text = "Steam not detected."; return; }
            try
            {
                LocalSettings.SaveSteamPath(null);
                _steamRoot = detected;
                _startupWarning = null;
                input.Text = detected;
                status.Text = "Automatic Steam detection enabled.";
            }
            catch (Exception ex) { status.Text = $"Could not save settings: {ex.Message}"; }
        }));
        panel.Children.Add(status);
    }
}
