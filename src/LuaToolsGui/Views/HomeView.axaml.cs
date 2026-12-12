using Avalonia.Controls;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

public partial class HomeView : UserControl
{
    private readonly HomeViewModel _viewModel;

    public HomeView(HomeViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        SizeChanged += (_, args) => Classes.Set("wide", args.NewSize.Width >= 900);
        Loaded += async (_, _) => await _viewModel.LoadAsync();
    }
}
