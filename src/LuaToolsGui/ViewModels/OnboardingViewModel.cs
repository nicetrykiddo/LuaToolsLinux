using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Models;
using LuaToolsGui.Services;

namespace LuaToolsGui.ViewModels;

/// <summary>
/// First-run setup distinguishes required checks from optional operations.
/// The checks report local configuration, not Steam account or game-install readiness.
/// </summary>
public partial class OnboardingViewModel : ObservableObject
{
    private readonly AuthService _auth;
    private readonly CacheService _cache;
    private readonly SettingsService _settings;
    private readonly UnlockerService _unlocker;
    private readonly SteamService _steam;
    private readonly PluginInstallerService _installer;
    private readonly ToastService _toast;

    public OnboardingViewModel(AuthService auth, CacheService cache, SettingsService settings,
        UnlockerService unlocker, SteamService steam, PluginInstallerService installer, ToastService toast)
    {
        _auth = auth;
        _cache = cache;
        _settings = settings;
        _unlocker = unlocker;
        _steam = steam;
        _installer = installer;
        _toast = toast;
        _auth.AuthStateChanged += () => IsSignedIn = _auth.IsSignedIn;
        IsSignedIn = _auth.IsSignedIn;
    }

    /// <summary>Whether the overlay is visible. Set true by App on a fresh first launch.</summary>
    [ObservableProperty] private bool _isOpen;

    /// <summary>Set by App: refresh the Home dashboard after onboarding applies its actions (so the mode
    /// and plugin status tiles reflect the fresh install).</summary>
    public Func<Task>? RefreshHome { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGuest))]
    private bool _isSignedIn;
    public bool IsGuest => !IsSignedIn;

    [ObservableProperty] private bool _isSigningIn;

    // Native module installation requires an explicit selection on Linux.
    [ObservableProperty] private bool _applyRecommended = !OperatingSystem.IsLinux();
    [ObservableProperty] private bool _installPlugin = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotBusy))]
    private bool _isBusy;
    public bool NotBusy => !IsBusy;

    [ObservableProperty] private string _dependencyReport = "";
    [ObservableProperty] private string _setupMessage = "Review your dependencies and choose the setup options below.";
    [ObservableProperty] private string _setupError = "";
    [ObservableProperty] private string _finishLabel = "Set up LuaTools";
    [ObservableProperty] private bool _setupReady;
    [ObservableProperty] private bool _canContinueWithoutOptional;
    private bool _recommendedDone;
    private bool _pluginDone;
    private bool _restartPending;
    private bool _waitingForSteam;
    public Action? RequestSettings { get; set; }

    public void OpenSetup(bool review = false)
    {
        if (IsBusy) return;
        if (review && _cache.OnboardingComplete)
        {
            ApplyRecommended = false;
            InstallPlugin = false;
            _recommendedDone = false;
            _pluginDone = false;
        }
        _waitingForSteam = false;
        SetupReady = false;
        CanContinueWithoutOptional = false;
        SetupError = "";
        SetupMessage = "Review the local dependency checks and choose your setup options.";
        FinishLabel = "Set up LuaTools";
        RefreshChecks();
        IsOpen = true;
    }

    /// <summary>
    /// First-run setup for the packaged desktop. Configure the bundled overlay
    /// and install the pinned native integration when no backend is already present.
    /// Never stop Steam automatically or replace a user's existing integration.
    /// </summary>
    public async Task InitializeFirstRunAsync()
    {
        if (_cache.OnboardingComplete || IsBusy || IsSigningIn) return;
        OpenSetup();
        if (!OperatingSystem.IsLinux()) return;

        ApplyRecommended = !_recommendedDone && !_steam.HasSlsSteam &&
            !_steam.HasSteamFlipper &&
            (_unlocker.SelectedMode is null or UnlockerMode.SlsSteam);
        InstallPlugin = OverlayAutoStart.IsEnabled();
        IsBusy = true;
        SetupMessage = "Detecting Steam and preparing LuaTools…";
        FinishLabel = "Setting up…";
        var optionalErrors = new List<string>();
        try
        {
            if (!_steam.IsValid)
                throw new InvalidOperationException("Native Steam was not found. Install Steam or select its location in Settings.");

            if (InstallPlugin && !_pluginDone)
            {
                SetupMessage = "Configuring Steam Store integration…";
                try
                {
                    _pluginDone = await Task.Run(() =>
                    {
                        if (!OverlayAutoStart.IsEnabled()) return false;
                        OverlaySetup.EnsureBrowserMarker(_steam);
                        return OverlayAutoStart.IsWatchActive() ||
                            (OverlayAutoStart.ActivateWatch() && OverlayAutoStart.IsWatchActive());
                    });
                    if (!_pluginDone)
                        throw new InvalidOperationException("Steam-session watcher is not active. Check the user systemd session or review Store integration settings.");
                }
                catch (Exception ex) { optionalErrors.Add("Store integration: " + ex.Message); }
            }

            if (ApplyRecommended)
            {
                if (SteamService.IsSteamRunning())
                {
                    _waitingForSteam = true;
                    CanContinueWithoutOptional = true;
                    SetupMessage = "Exit Steam normally. SLSsteam setup will resume automatically.";
                    SetupError = string.Join(Environment.NewLine, optionalErrors);
                    FinishLabel = "Retry setup";
                    return;
                }

                SetupMessage = "Installing and verifying SLSsteam…";
                try
                {
                    var result = await _unlocker.InstallAsync(UnlockerMode.SlsSteam);
                    _recommendedDone = result.Success;
                    if (!result.Success)
                        optionalErrors.Add("SLSsteam: " + (result.Error ?? "Setup failed."));
                }
                catch (Exception ex) { optionalErrors.Add("SLSsteam: " + ex.Message); }
            }

            if (optionalErrors.Count != 0)
            {
                CanContinueWithoutOptional = true;
                throw new InvalidOperationException(string.Join(Environment.NewLine, optionalErrors));
            }

            _cache.OnboardingComplete = true;
            SetupReady = true;
            SetupMessage = "Ready — automatic desktop setup completed. Start Steam to verify integration.";
            FinishLabel = "Continue";
            IsOpen = false;
        }
        catch (Exception ex)
        {
            SetupReady = false;
            SetupError = ex.Message;
            SetupMessage = "Automatic setup needs attention. Review the checks and retry.";
            FinishLabel = "Retry setup";
        }
        finally
        {
            RefreshChecks();
            IsBusy = false;
            if (RefreshHome is not null)
                try { await RefreshHome(); } catch { /* status refresh is best effort */ }
        }
    }

    public async Task ResumeFirstRunIfSteamClosedAsync()
    {
        if (!_waitingForSteam || !IsOpen || IsBusy || IsSigningIn ||
            _cache.OnboardingComplete || SteamService.IsSteamRunning()) return;
        // A user who deselected native integration while waiting has opted out.
        if (!ApplyRecommended)
        {
            _waitingForSteam = false;
            return;
        }
        _waitingForSteam = false;
        await InitializeFirstRunAsync();
    }

    [RelayCommand]
    private void RefreshChecks()
    {
        var lines = new List<string> { ".NET runtime — running" };
        try
        {
            lines.Add(_steam.IsValid ? "Native Steam — detected" : "Native Steam — missing or Steam path is incorrect");
            if (OperatingSystem.IsLinux())
            {
                var sls = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "SLSsteam");
                bool slsPresent = File.Exists(Path.Combine(sls, "path", "steam")) && File.Exists(Path.Combine(sls, "SLSsteam.so"));
                lines.Add(slsPresent ? "SLSsteam — files detected (optional)" : "SLSsteam — not detected (optional)");
                bool packaged = OverlayAutoStart.IsPackaged && File.Exists("/usr/lib/systemd/user/luatools-steam-session.path") && File.Exists("/usr/lib/systemd/user/luatools-steam-session.service");
                lines.Add(packaged ? "Steam-session watcher — packaged" : "Steam-session watcher — missing (install the packaged build)");
                lines.Add(File.Exists("/usr/bin/systemctl") ? "systemd — available" : "systemd — unavailable");
                string helpers = Path.Combine(AppContext.BaseDirectory, "tools", "depotdownloader");
                lines.Add(Directory.Exists(helpers) && Directory.EnumerateFiles(helpers).Any() ? "Depot helper — files detected" : "Depot helper — missing (optional for basic setup)");
                lines.Add(File.Exists("/usr/bin/wine") ? "Wine — detected (optional)" : "Wine — not detected (optional)");
            }
            lines.Add(_installer.IsInstalledLocally() ? "Store integration — configured" : "Store integration — not configured (optional)");
        }
        catch (Exception ex) { lines.Add("Dependency check failed: " + ex.Message); }
        DependencyReport = string.Join(Environment.NewLine, lines);
    }

    [RelayCommand]
    private void OpenSettings()
    {
        if (IsBusy) return;
        IsOpen = false;
        RequestSettings?.Invoke();
    }

    /// <summary>Sign-in error text (shown under the sign-in button); null when none.</summary>
    [ObservableProperty] private string? _statusLine;

    [RelayCommand]
    private void SetApplyRecommended(bool value) { if (!IsBusy && !SetupReady) ApplyRecommended = value; }

    [RelayCommand]
    private void SetInstallPlugin(bool value) { if (!IsBusy && !SetupReady) InstallPlugin = value; }

    [RelayCommand]
    private async Task SignIn()
    {
        if (IsSigningIn) return;
        IsSigningIn = true;
        StatusLine = null;
        try { await _auth.SignInAsync(); }
        catch (Exception ex) { StatusLine = ex.Message; }
        finally { IsSigningIn = false; }
    }

    [RelayCommand]
    private void ContinueWithoutOptional()
    {
        if (IsBusy || IsSigningIn || !CanContinueWithoutOptional) return;
        _waitingForSteam = false;
        try
        {
            _cache.OnboardingComplete = true;
            CanContinueWithoutOptional = false;
            IsOpen = false;
            _toast.ShowAction(Resources.Strings.Onboarding_Title,
                "Desktop setup completed. Failed optional steps remain unavailable.",
                "Review setup", () => OpenSetup(review: true), error: true);
        }
        catch (Exception ex)
        {
            SetupError = "Could not save setup status: " + ex.Message;
        }
    }

    [RelayCommand]
    private async Task Finish()
    {
        if (IsBusy || IsSigningIn) return;
        if (SetupReady)
        {
            IsOpen = false;
            return;
        }
        _waitingForSteam = false;
        IsBusy = true;
        CanContinueWithoutOptional = false;
        SetupError = "";
        SetupMessage = "Checking requirements…";
        FinishLabel = "Setting up…";
        var errors = new List<string>();
        var optionalErrors = new List<string>();
        try
        {
            RefreshChecks();
            if (!_steam.IsValid)
                throw new InvalidOperationException("Native Steam was not found. Install Steam through your package manager or select its location in Settings.");
            bool applyRecommended = ApplyRecommended && !_recommendedDone;
            bool installPlugin = InstallPlugin && !_pluginDone;
            if (installPlugin && OperatingSystem.IsLinux() &&
                (!OverlayAutoStart.IsPackaged || !File.Exists("/usr/lib/systemd/user/luatools-steam-session.path") ||
                 !File.Exists("/usr/lib/systemd/user/luatools-steam-session.service")))
            {
                optionalErrors.Add("Store integration: Steam-session startup files are missing. Install the current LuaTools package.");
                installPlugin = false;
            }

            // Never interrupt a Linux Steam session to install a native module.
            if (OperatingSystem.IsLinux() && applyRecommended && SteamService.IsSteamRunning())
                throw new InvalidOperationException("Exit Steam normally before installing or updating native Steam integration, then retry.");

            if (!OperatingSystem.IsLinux() && (applyRecommended || installPlugin) && SteamService.IsSteamRunning())
            {
                SetupMessage = "Closing Steam for setup…";
                _restartPending = true;
                await Task.Run(_steam.StopSteam);
                if (SteamService.IsSteamRunning())
                    throw new InvalidOperationException("Steam did not close. Exit Steam normally, then retry.");
            }

            // Keep the existing install operations and user's choices; do not reinstall
            // a step that already succeeded during this setup session.
            if (applyRecommended)
            {
                SetupMessage = "Applying selected settings…";
                try
                {
                    _settings.FastFetch = true;
                    var result = await _unlocker.InstallAsync(OperatingSystem.IsLinux()
                        ? UnlockerMode.SlsSteam : UnlockerMode.Bst);
                    _recommendedDone = result.Success;
                    if (!result.Success) optionalErrors.Add("Optional Steam integration: " + (result.Error ?? "Setup failed."));
                }
                catch (Exception ex) { optionalErrors.Add("Optional Steam integration: " + ex.Message); }
            }

            if (installPlugin)
            {
                SetupMessage = "Configuring Store integration…";
                try
                {
                    var (ok, error) = await _installer.InstallAsync(null);
                    _pluginDone = ok && (!OperatingSystem.IsLinux() ||
                        await Task.Run(OverlayAutoStart.IsWatchActive));
                    if (!_pluginDone) optionalErrors.Add("Store integration: " + (error ?? "Steam-session watcher is not active."));
                }
                catch (Exception ex) { optionalErrors.Add("Store integration: " + ex.Message); }
            }
        }
        catch (Exception ex) { errors.Add(ex.Message); }
        finally
        {
            if (_restartPending)
            {
                SetupMessage = "Restoring Steam…";
                try
                {
                    if (SteamService.IsSteamRunning() || await Task.Run(_steam.StartSteam))
                        _restartPending = false;
                    else errors.Add("Steam could not restart. Open Steam normally, then retry.");
                }
                catch (Exception ex) { errors.Add("Steam restart: " + ex.Message); }
            }
            RefreshChecks();
            if (errors.Count == 0 && optionalErrors.Count == 0)
            {
                try
                {
                    _cache.OnboardingComplete = true;
                    SetupReady = true;
                    SetupMessage = "Ready — selected setup completed. Start Steam to check the Store integration.";
                    FinishLabel = "Continue";
                }
                catch (Exception ex) { errors.Add("Could not save setup status: " + ex.Message); }
            }
            if (errors.Count != 0 || optionalErrors.Count != 0)
            {
                SetupReady = false;
                CanContinueWithoutOptional = errors.Count == 0 && optionalErrors.Count != 0;
                SetupError = string.Join(Environment.NewLine, errors.Concat(optionalErrors));
                SetupMessage = CanContinueWithoutOptional
                    ? "Optional setup failed. Retry, or continue without the failed steps. Verification is unchanged."
                    : "Setup needs attention. Fix the issue and retry; completed steps are preserved.";
                FinishLabel = "Retry setup";
            }
            IsBusy = false;
            if (RefreshHome is not null)
                try { await RefreshHome(); } catch { /* status refresh is best effort */ }
        }
    }
}
