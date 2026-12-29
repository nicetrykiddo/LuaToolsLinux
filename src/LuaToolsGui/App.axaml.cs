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
                services.AddSingleton<SteamInstallCoordinator>();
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
                services.AddSingleton<LinuxPackageUpdateService>();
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
        try
        {
            await _host.StartAsync();
            if (Program.SmokeTest) return;
            // Combine update notifications: showing two independent toasts on startup
            // hides whichever arrived first. No privileged actions without user approval.
            if (_host.Services.GetRequiredService<SettingsService>().AutomaticApplicationUpdates)
                _ = Task.Run(async () =>
                {
                    var appUpdates = _host.Services.GetRequiredService<UpdateService>();
                    var packages = _host.Services.GetRequiredService<LinuxPackageUpdateService>();
                    LinuxPackageUpdateService.SlsRelease? sls = null;
                    try { await appUpdates.CheckAndStageAsync(); }
                    catch (Exception ex) { Console.Error.WriteLine("LuaTools update check: " + ex.Message); }
                    try { sls = await packages.CheckSlsAsync(); }
                    catch (Exception ex) { Console.Error.WriteLine("SLSsteam update check: " + ex.Message); }

                    bool app = appUpdates.PackageRevisionStatus?.StartsWith(
                        "Update available:", StringComparison.Ordinal) == true;
                    if (!app && sls is null) return;
                    var toast = _host.Services.GetRequiredService<ToastService>();
                    if (app && sls is not null)
                        toast.ShowAction("LuaTools and upstream SLSsteam updates available",
                            "Both packages have updates. Each pacman operation requires your authorization.",
                            "Update both",
                            () => ConfirmPackageUpdate("LuaTools and SLSsteam", async () =>
                            {
                                string gui = await packages.RebuildLuaToolsAsync();
                                string hook = await packages.UpdateSlsAsync();
                                return gui + "\n" + hook;
                            }));
                    else if (app)
                        toast.ShowAction("LuaTools update available",
                            appUpdates.PackageRevisionStatus!, "Build & install",
                            () => ConfirmPackageUpdate("LuaTools", () => packages.RebuildLuaToolsAsync()));
                    else
                        toast.ShowAction("Upstream SLSsteam update available",
                            "AceSLS " + sls!.Tag + " is available. Restart Steam after installation.",
                            "Update via pacman",
                            () => ConfirmPackageUpdate("SLSsteam", () => packages.UpdateSlsAsync()));
                });
        }
        catch (Exception ex)
        {
            _host.Services.GetRequiredService<ToastService>()
                .Show("Startup failed", ex.Message, error: true);
        }
    }

    private async void ConfirmPackageUpdate(string package, Func<Task<string>> install)
    {
        var confirm = await Platform.DialogService.ShowAsync(
            "Download/build the official " + package + " package and install it with pacman? " +
            "Your desktop's Polkit agent will request administrator authorization. " +
            "Steam and LuaTools will not be forcibly restarted.",
            "Update " + package, Platform.DialogButton.YesNo,
            Platform.DialogIcon.Warning, Platform.DialogResult.No);
        if (confirm != Platform.DialogResult.Yes) return;

        var toast = _host.Services.GetRequiredService<ToastService>();
        toast.Show("Updating " + package, "Preparing package as your normal user…");
        _ = Task.Run(async () =>
        {
            try
            {
                string result = await install();
                toast.Show("Update " + package, result,
                    error: result.Contains("failed", StringComparison.OrdinalIgnoreCase) ||
                           result.Contains("unavailable", StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex) { toast.Show("Update " + package, ex.Message, error: true); }
        });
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
