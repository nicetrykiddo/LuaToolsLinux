using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using LuaToolsGui.Services;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

public partial class FixesView : UserControl
{
    private readonly FixesViewModel _viewModel;

    public FixesView(FixesViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        _viewModel.ScrollToTop = ScrollGridToTop;
        Loaded += async (_, _) => await _viewModel.LoadAsync();
    }

    private void ScrollGridToTop()
    {
        if (FixesView.FindDescendant<ScrollViewer>(GameScroller) is { } sv) sv.ScrollToHome();
    }

    private static T? FindDescendant<T>(Visual root) where T : Visual
    {
        foreach (var child in root.GetVisualChildren())
        {
            if (child is T match) return match;
            if (FindDescendant<T>(child) is { } found) return found;
        }
        return null;
    }

    private void Scrim_Click(object? sender, PointerPressedEventArgs e) =>
        _viewModel.CloseDetailCommand.Execute(null);

    private void Close_Click(object? sender, RoutedEventArgs e) =>
        _viewModel.CloseDetailCommand.Execute(null);
}
