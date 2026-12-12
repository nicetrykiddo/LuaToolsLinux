using Avalonia.Controls;
using LuaToolsGui.Controls;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

/// <summary>
/// Modal launch-option editor, opened from the Manage flyout. Mirrors SteamEdit's LaunchEditor: entry
/// list on the left, fields for the selected entry on the right.
/// </summary>
public partial class LaunchOptionsDialog : Window
{
    private readonly LaunchOptionsViewModel _viewModel;

    /// <summary>True when the user clicked Save; false when they clicked Cancel or closed the window.</summary>
    public bool DialogResult { get; private set; }

    public LaunchOptionsDialog(LaunchOptionsViewModel viewModel, long appId, string gameName)
    {
        InitializeComponent();
        Classes.Set("motionOn", DesktopMotion.Enabled);
        DataContext = _viewModel = viewModel;

        // The VM owns the outcome; the window just closes when told to. Guarded because Save can run
        // before the window is shown if loading fails instantly.
        _viewModel.CloseWith = ok =>
        {
            DialogResult = ok;
            Close();
        };

        Opened += async (_, _) =>
        {
            DesktopMotion.Play(this.FindControl<Grid>("Root")!, 190, 6);
            await _viewModel.LoadAsync(appId, gameName);
        };
    }
}
