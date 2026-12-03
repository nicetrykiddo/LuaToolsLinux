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
    public static DialogResult Show(
        string text,
        string title,
        DialogButton buttons = DialogButton.OK,
        DialogIcon icon = DialogIcon.None,
        DialogResult defaultResult = DialogResult.OK)
    {
        if (Dispatcher.UIThread.CheckAccess())
            return ShowSync(text, title, buttons, icon, defaultResult);

        return Dispatcher.UIThread.Invoke(() =>
            ShowSync(text, title, buttons, icon, defaultResult));
    }

    private static DialogResult ShowSync(
        string text, string title, DialogButton buttons, DialogIcon icon, DialogResult defaultResult)
    {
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

        DialogResult result = defaultResult;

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
            window.ShowDialog(main); // ShowDialog(parent) also sets window.Owner
        }
        else
        {
            window.Show();
        }
        return result;
    }
}

/// <summary>Convenience aliases matching the WPF MessageBox semantics the ViewModels used.</summary>
public static class MsgBox
{
    public static bool Confirm(string body, string title) =>
        DialogService.Show(body, title, DialogButton.OKCancel, DialogIcon.Warning) == DialogResult.OK;

    public static void ShowError(string body, string title) =>
        DialogService.Show(body, title, DialogButton.OK, DialogIcon.Error);
}