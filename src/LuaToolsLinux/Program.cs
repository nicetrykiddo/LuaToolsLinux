using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using System.Diagnostics;

namespace LuaToolsLinux;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            PrepareFontCache();
            return AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            return 1;
        }
    }

    private static void PrepareFontCache()
    {
        if (!OperatingSystem.IsLinux()) return;
        string? cacheRoot = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        if (string.IsNullOrWhiteSpace(cacheRoot) || !Path.IsPathFullyQualified(cacheRoot))
            cacheRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
        string fontCache = Path.Combine(cacheRoot, "fontconfig");
        try
        {
            if (Directory.Exists(fontCache) && Directory.EnumerateFiles(fontCache, "*.cache-*").Any()) return;
            using var process = Process.Start(new ProcessStartInfo("fc-cache")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                ArgumentList = { "-f" },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (process is not null && !process.WaitForExit(10_000)) process.Kill(entireProcessTree: true);
        }
        catch { /* fontconfig tools are optional */ }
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
