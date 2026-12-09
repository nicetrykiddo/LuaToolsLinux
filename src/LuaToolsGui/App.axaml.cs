using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LuaToolsGui.Models;
using LuaToolsGui.Services;
using LuaToolsGui.ViewModels;
using LuaToolsGui.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LuaToolsGui;

public partial class App : Application
{
    private readonly IHost _host;

    public App()
    {
        Directory.CreateDirectory(AppPaths.DataDir);
        if (OperatingSystem.IsLinux())
            File.SetUnixFileMode(AppPaths.DataDir,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        _host = Host.CreateDefaultBuilder()
            .ConfigureServices(services =>
            {
                services.AddSingleton<SettingsService>();
                services.AddSingleton<Platform.IPlatformService, Platform.LinuxPlatformService>();
                services.AddSingleton<CacheService>();
                services.AddSingleton<SteamService>();
                services.AddSingleton<Services.GameData.GameStatsService>();
                services.AddSingleton<Services.GameData.PlaytimeService>();
                services.AddSingleton<SteamAppListCache>();
                services.AddSingleton<SteamAppInfoCache>();
                services.AddSingleton<CoverCache>();
                services.AddSingleton<ToastService>();
                services.AddSingleton<SteamDepotInfo>();
                services.AddSingleton<LuaVault>();
                services.AddSingleton<Services.AppInfo.LaunchModStore>();
                services.AddSingleton<Services.AppInfo.LaunchOptionsService>();
                services.AddSingleton<LuaInstaller>();
                services.AddSingleton<SteamLibraryService>();
                services.AddSingleton<DonateKeysService>();
                services.AddSingleton<AnalyticsService>();
                services.AddSingleton<GithubProxy>();
                services.AddSingleton<HardwareAppIdService>();
                services.AddSingleton<SteamlessService>();
                services.AddSingleton<SteamAutoCrackService>();
                services.AddSingleton<CloudRedirectService>();
                services.AddSingleton<DepotDownloaderService>();
                services.AddSingleton<DepotCacheMigrationService>();
                services.AddSingleton<AppliedFixIndexService>();
                services.AddSingleton<UnlockerService>();
                services.AddSingleton<PluginInstallerService>();
                services.AddTransient<DropInstallViewModel>();
                services.AddSingleton<AuthService>();
                services.AddSingleton<LuaToolsApiClient>();
                services.AddSingleton<HubcapService>();
                services.AddSingleton<UpdateService>();
                services.AddSingleton<Services.Downloads.DownloadQueue>();
                services.AddHostedService(sp => sp.GetRequiredService<Services.Downloads.DownloadQueue>());
                services.AddSingleton<Services.Downloads.ManifestJobFactory>();
                services.AddHostedService<DesktopQueueCommandService>();
                services.AddSingleton<CefInjectorService>();
                if (!OperatingSystem.IsLinux())
                {
                    services.AddSingleton<PluginAddService>();
                    services.AddHostedService<HttpServerService>();
                    services.AddHostedService(sp => sp.GetRequiredService<CefInjectorService>());
                }
                services.AddSingleton<DownloadViewModel>();
                services.AddSingleton<SettingsViewModel>();
                services.AddSingleton<ManageViewModel>();
                services.AddSingleton<BuildsViewModel>();
                services.AddTransient<LaunchOptionsViewModel>();
                services.AddSingleton<HomeViewModel>();
                services.AddSingleton<ModeViewModel>();
                services.AddSingleton<FixesViewModel>();
                services.AddSingleton<DownloadsViewModel>();
                services.AddSingleton<PluginViewModel>();
                services.AddSingleton<OnboardingViewModel>();
                services.AddSingleton<MainViewModel>();
                services.AddSingleton<HomeView>();
                services.AddSingleton<DownloadView>();
                services.AddSingleton<DownloadsView>();
                services.AddSingleton<ManageView>();
                services.AddSingleton<BuildsView>();
                services.AddSingleton<ModeView>();
                services.AddSingleton<FixesView>();
                services.AddSingleton<PluginView>();
                services.AddSingleton<SettingsView>();
                services.AddSingleton<MainWindow>();
            })
            .Build();
    }

    public override void Initialize() => Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        var dnsSettings = _host.Services.GetRequiredService<SettingsService>();
        AppHttp.ModeProvider = () => dnsSettings.DnsMode;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = _host.Services.GetRequiredService<MainWindow>();
            _ = StartBackgroundServicesAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async Task StartBackgroundServicesAsync()
    {
        // SteamFlipper's Linux build deliberately has no steamui pattern. Its default diagnostic
        // dialog otherwise appears on every Steam launch, even with working ownership hooks.
        try
        {
            var steam = _host.Services.GetRequiredService<SteamService>();
            if (steam.HasSteamFlipper && steam.EffectivePath is { } root)
                SteamFlipperConfig.DisableDiagnosticPopups(root);
        }
        catch { /* The Mode page still reports integration problems; startup must continue. */ }
        try
        {
            await _host.StartAsync();
            // Only portable/AppImage installations stage updates. The package manager owns AUR builds.
            _ = Task.Run(async () =>
            {
                try { await _host.Services.GetRequiredService<UpdateService>().CheckAndStageAsync(); }
                catch (Exception ex) { Console.Error.WriteLine("Auto-update check: " + ex.Message); }
            });
        }
        catch (Exception ex)
        {
            _host.Services.GetRequiredService<ToastService>()
                .Show("Startup failed", ex.Message, error: true);
        }
    }

    /// <summary>Finish service shutdown after Avalonia's UI loop returns to Program.Main.</summary>
    internal async Task ShutdownAsync()
    {
        try { await _host.StopAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
        catch { /* the desktop session is already closed */ }
        finally
        {
            _host.Services.GetRequiredService<UpdateService>().TryApplyOnExit();
            _host.Dispose();
        }
    }
}
