using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using LuaToolsGui.Platform;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

public partial class BuildsView : UserControl
{
    private readonly BuildsViewModel _viewModel;

    public BuildsView(BuildsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        // On a page change, jump the list back to the top (the new page starts fresh).
        _viewModel.ScrollToTop = ScrollListToTop;
        // Re-scan stplug-in each time the page is shown (lua files change as games are added/switched).
        Loaded += async (_, _) => await _viewModel.LoadAsync();
    }

    /// <summary>Scroll the game list back to offset 0. Dispatched so it runs after the new page's items
    /// have been laid out (the ScrollViewer exists once the control is templated).</summary>
    private void ScrollListToTop() => UiThread.Post(() =>
    {
        if (FindDescendant<ScrollViewer>(GameList) is { } sv) sv.ScrollToHome();
    });

    private static T? FindDescendant<T>(Visual root) where T : Visual
    {
        foreach (var child in root.GetVisualChildren())
        {
            if (child is T match) return match;
            if (FindDescendant<T>(child) is { } found) return found;
        }
        return null;
    }

    // Both fire as a virtualized game row is realized/scrolled into view. Resolve its cover.
    // EnsureResolvedAsync is idempotent (skips if a cover is already loaded), so double-firing is safe.
    private void GameRow_DataContextChanged(object? sender, EventArgs e)
    {
        if (sender is Control { DataContext: LuaTileViewModel game }) _viewModel.ResolveGame(game);
    }

    private void GameRow_Loaded(object? sender, RoutedEventArgs e)
    {
        if (sender is Control c)
        {
            // Subscribed in code: Avalonia can't wire DataContextChanged from XAML.
            c.DataContextChanged -= GameRow_DataContextChanged;
            c.DataContextChanged += GameRow_DataContextChanged;
            if (c.DataContext is LuaTileViewModel game) _viewModel.ResolveGame(game);
        }
    }
}
