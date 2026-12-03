using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace LuaToolsGui.Platform;

/// <summary>
/// Cross-platform folder picker (drop-in for the WPF <c>Microsoft.Win32.OpenFolderDialog</c> the
/// ViewModels used). Uses the XDG-native StorageProvider on Linux.
/// </summary>
public static class FolderPicker
{
    /// <summary>Show a modal folder picker. Returns the chosen path, or null if cancelled.</summary>
    public static async Task<string?> PickFolderAsync(
        string? initialDirectory = null, string? title = null)
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime
            { MainWindow: { } main } || TopLevel.GetTopLevel(main) is not { } top)
            return null;

        var options = new FolderPickerOpenOptions { Title = title, AllowMultiple = false };
        if (!string.IsNullOrEmpty(initialDirectory) && Directory.Exists(initialDirectory))
            options.SuggestedStartLocation =
                await top.StorageProvider.TryGetFolderFromPathAsync(initialDirectory);

        var folders = await top.StorageProvider.OpenFolderPickerAsync(options);
        return folders.Count > 0 ? folders[0].Path.LocalPath : null;
    }
}