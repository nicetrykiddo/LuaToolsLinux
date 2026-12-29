using System.IO;
using System.Linq;
using System.Text;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using LuaToolsGui.Services;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

/// <summary>
/// Reusable drag-and-drop install box. Set its DataContext to a <see cref="DropInstallViewModel"/>;
/// it forwards dropped file paths to the VM and reflects drag-over highlight.
/// </summary>
public partial class DropZone : UserControl
{
    public DropZone()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragEnterEvent, OnDragEnter);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private DropInstallViewModel? Vm => DataContext as DropInstallViewModel;

    /// <summary>
    /// The link text for the drag in progress, resolved ONCE on DragEnter. DragOver fires continuously
    /// while the mouse moves, and pulling the payload out of the data object on every one of those just
    /// to re-run the same regexes is wasted work. Null when this drag carries no usable link.
    /// </summary>
    private string? _dragLink;

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        _dragLink = LinkTextFrom(e.Data);
        UpdateDrag(e, entering: true);
    }

    private void OnDragOver(object? sender, DragEventArgs e) => UpdateDrag(e, entering: true);

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        _dragLink = null;
        if (Vm is not null) Vm.IsDragOver = false;
    }

    private void UpdateDrag(DragEventArgs e, bool entering)
    {
        var files = e.Data.GetFiles();
        bool hasFiles = files is not null && files.Count() > 0;
        bool hasLink = !hasFiles && SteamLinkParser.AppIdFrom(_dragLink) is not null;

        e.DragEffects = hasFiles || hasLink ? DragDropEffects.Copy : DragDropEffects.None;
        if (Vm is not null) Vm.IsDragOver = (hasFiles || hasLink) && entering;
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (Vm is not null) Vm.IsDragOver = false;
        string? link = _dragLink;
        _dragLink = null;

        var files = e.Data.GetFiles();
        if (files is not null && files.Count() > 0)
        {
            string[] paths = files.Select(f => f.Path.LocalPath).ToArray();
            if (Vm is not null) await Vm.HandleDropAsync(paths);
            return;
        }

        // A dragged SteamDB / Steam link → install that appid, same as luatools://install/<id>.
        if (Vm is not null) await Vm.TryHandleLinkAsync(link ?? LinkTextFrom(e.Data));
    }

    /// <summary>
    /// Browser drag formats differ by platform. Prefer a valid URL in plain text,
    /// but fall back to URI lists (Chromium), Mozilla URLs (Firefox), and legacy
    /// URL formats. Do not treat a filesystem path as a web link.
    /// </summary>
    private static string? LinkTextFrom(IDataObject data)
    {
        foreach (string format in new[] { "text/plain", DataFormats.Text, "text/uri-list",
            "text/x-moz-url", "UniformResourceLocatorW", "UniformResourceLocator" })
        {
            if (data.Get(format) is string s && SteamLinkParser.AppIdFrom(s) is not null)
                return s;
        }
        return null;
    }

    // "Browse files…". A non-drag way to add files. Feeds the same VM install path as a drop.
    private async void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = LuaToolsGui.Resources.Strings.Drop_Picker_Title,
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("LuaTools imports")
            {
                Patterns = ["*.lua", "*.manifest", "*.zip"]
            }]
        });

        if (files.Count() > 0 && Vm is not null)
        {
            string[] paths = files.Select(f => f.Path.LocalPath).ToArray();
            await Vm.HandleDropAsync(paths);
        }
    }
}
