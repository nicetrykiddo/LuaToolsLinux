using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace LuaToolsGui.Platform;

public enum DialogButton { OK, OKCancel, YesNo, YesNoCancel }
public enum DialogIcon { None, Question, Warning, Error, Info }
public enum DialogResult { OK, Cancel, Yes, No }

/// <summary>
/// Cross-platform modal message box (drop-in for the WPF <c>MessageBox</c> calls the original
/// used in ViewModels). Renders a small themed dialog window on Avalonia.
/// </summary>
public static class DialogService
{
    /// <summary>
    /// Avalonia dialogs are asynchronous: ShowDialog returns a Task immediately.
    /// Callers MUST await the real button choice before changing files or Steam.
    /// </summary>
    public static async Task<DialogResult> ShowAsync(
        string text, string title,
        DialogButton buttons = DialogButton.OK,
        DialogIcon icon = DialogIcon.None,
        DialogResult defaultResult = DialogResult.OK)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            var pending = new TaskCompletionSource<DialogResult>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            Dispatcher.UIThread.Post(async () =>
            {
                try { pending.TrySetResult(await ShowAsync(text, title, buttons, icon, defaultResult)); }
                catch (Exception ex) { pending.TrySetException(ex); }
            });
            return await pending.Task;
        }

        var window = new Window
        {
            Title = title,
            Width = 420,
            MaxWidth = 460,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            ShowInTaskbar = false,
        };

        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 16 };

        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        if (icon != DialogIcon.None)
        {
            string glyph = icon switch
            {
                DialogIcon.Question => "?",
                DialogIcon.Warning => "!",
                DialogIcon.Error => "\u26A0",
                _ => "\u2139",
            };
            string color = icon switch
            {
                DialogIcon.Error => "#f87171",
                DialogIcon.Warning => "#fbbf24",
                DialogIcon.Question => "#60a5fa",
                _ => "#a78bfa",
            };
            header.Children.Add(new TextBlock
            {
                Text = glyph,
                FontSize = 18,
                FontWeight = FontWeight.Bold,
                Foreground = new SolidColorBrush(Color.Parse(color)),
                VerticalAlignment = VerticalAlignment.Top,
            });
        }

        header.Children.Add(new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 320,
        });
        panel.Children.Add(header);

        var buttonsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
        };

        // Closing with X/Escape must never silently select a destructive default.
        DialogResult result = DismissResult(buttons);

        void Add(DialogResult r, string label)
        {
            var b = new Button
            {
                Content = label,
                MinWidth = 80,
                IsDefault = r == defaultResult,
                IsCancel = r is DialogResult.Cancel or DialogResult.No,
            };
            b.Click += (_, _) => { result = r; window.Close(); };
            buttonsPanel.Children.Add(b);
        }

        switch (buttons)
        {
            case DialogButton.OK:
                Add(DialogResult.OK, "OK");
                break;
            case DialogButton.OKCancel:
                Add(DialogResult.Cancel, "Cancel");
                Add(DialogResult.OK, "OK");
                break;
            case DialogButton.YesNo:
                Add(DialogResult.No, "No");
                Add(DialogResult.Yes, "Yes");
                break;
            case DialogButton.YesNoCancel:
                Add(DialogResult.Cancel, "Cancel");
                Add(DialogResult.No, "No");
                Add(DialogResult.Yes, "Yes");
                break;
        }
        panel.Children.Add(buttonsPanel);

        window.Content = panel;

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } main })
        {
            await window.ShowDialog(main);
        }
        else
        {
            // Headless/standalone preview: still wait until the window closes.
            var closed = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult(true);
            window.Show();
            await closed.Task;
        }
        return result;
    }

    internal static DialogResult DismissResult(DialogButton buttons) => buttons switch
    {
        DialogButton.OKCancel or DialogButton.YesNoCancel => DialogResult.Cancel,
        DialogButton.YesNo => DialogResult.No,
        _ => DialogResult.OK
    };
}

/// <summary>Convenience aliases matching the WPF MessageBox semantics the ViewModels used.</summary>
public static class MsgBox
{
    public static async Task<bool> ConfirmAsync(string body, string title) =>
        await DialogService.ShowAsync(body, title, DialogButton.OKCancel,
            DialogIcon.Warning, DialogResult.Cancel) == DialogResult.OK;

    public static void ShowError(string body, string title) =>
        _ = DialogService.ShowAsync(body, title, DialogButton.OK, DialogIcon.Error);
}