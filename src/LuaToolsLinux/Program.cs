using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace LuaToolsLinux;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            return AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            return 1;
        }
    }
}

public sealed class App : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            if (desktop.Args?.Contains("--smoke-test", StringComparer.Ordinal) == true)
            {
                var appIdIndex = Array.IndexOf(desktop.Args, "--app-id");
                var appId = appIdIndex >= 0 && appIdIndex + 1 < desktop.Args.Length
                    ? desktop.Args[appIdIndex + 1] : null;
                window.Opened += (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    try { window.SmokeTest(appId); desktop.Shutdown(0); }
                    catch (Exception ex) { AppPaths.Log(ex); desktop.Shutdown(1); }
                });
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
