using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using LuaToolsGui.Platform;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

public partial class ManageView : UserControl
{
    private readonly ManageViewModel _viewModel;

    public ManageView(ManageViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        // On a page change, jump the grid back to the top (the new page starts fresh).
        _viewModel.ScrollToTop = ScrollGridToTop;
        // Re-scan stplug-in each time the page is shown (lua files change as games are added).
        Loaded += async (_, _) => await _viewModel.LoadAsync();
    }

    /// <summary>Scroll the tile grid back to offset 0. Dispatched so it runs after the new page's items
    /// have been laid out (the ScrollViewer exists once the control is templated).</summary>
    private void ScrollGridToTop() => UiThread.Post(() =>
    {
        TileScrollerViewport.CancelMotion();
        TileScrollerViewport.ScrollToHome();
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

    private T? FindAncestor<T>(Visual? node) where T : Visual
    {
        for (var n = node?.GetVisualParent(); n is not null; n = n.GetVisualParent())
            if (n is T match) return match;
        return null;
    }

    // Both fire as a virtualized tile is realized/scrolled into view. Resolve its cover.
    // EnsureResolvedAsync is idempotent (skips if a cover is already loaded), so double-firing is safe.
    private void Tile_DataContextChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.NewValue is LuaTileViewModel tile) _viewModel.ResolveTile(tile);
    }

    private void Tile_Loaded(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: LuaTileViewModel tile }) _viewModel.ResolveTile(tile);
    }

    // Click a tile -> toggle selection while in selection mode, otherwise open the detail flyout.
    private void Tile_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // Ignore clicks on a button/checkbox so they don't also trigger the tile action.
        if (e.Source is Visual src && FindAncestor<Button>(src) is not null)
            return;
        if (sender is not Control { DataContext: LuaTileViewModel tile }) return;

        if (_viewModel.IsSelecting) tile.IsSelected = !tile.IsSelected;
        else _viewModel.OpenDetailCommand.Execute(tile);
    }

    private void ToggleSelect_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: LuaTileViewModel tile })
            tile.IsSelected = !tile.IsSelected;
    }

    private void Scrim_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        _viewModel.CloseDetailCommand.Execute(null);
}
