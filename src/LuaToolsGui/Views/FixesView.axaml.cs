using Avalonia.Controls;
using Avalonia.Interactivity;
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
        _viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(FixesViewModel.SelectedGame)) return;
            FixDetailViewport.CancelMotion();
            FixDetailViewport.ScrollToHome();
        };
        Loaded += async (_, _) => await _viewModel.LoadAsync();
    }

    private void ScrollGridToTop()
    {
        GameScrollerViewport.CancelMotion();
        GameScrollerViewport.ScrollToHome();
    }

    private void Close_Click(object? sender, RoutedEventArgs e) =>
        _viewModel.CloseDetailCommand.Execute(null);
}
