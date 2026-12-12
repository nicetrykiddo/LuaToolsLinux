using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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
        _viewModel.ScrollToTop = ScrollGamesToTop;
        // Re-scan stplug-in each time the page is shown (lua files change as games are added).
        Loaded += async (_, _) => await _viewModel.LoadAsync();
    }

    private void ScrollGamesToTop() => UiThread.Post(() =>
    {
        GameListViewport.CancelMotion();
        GameListViewport.ScrollToHome();
    });

    private void GameRow_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: LuaTileViewModel tile }) return;

        if (_viewModel.IsSelecting) tile.IsSelected = !tile.IsSelected;
        else _viewModel.OpenDetailCommand.Execute(tile);
    }

    private void Scrim_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        _viewModel.CloseDetailCommand.Execute(null);
}
