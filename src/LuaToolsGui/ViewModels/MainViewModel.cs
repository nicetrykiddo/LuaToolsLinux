using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Services;

namespace LuaToolsGui.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly AuthService _auth;
    private readonly SteamService _steam;
    private readonly ToastService _toast;
    private readonly Func<Type, object?> _pageResolver;

    public OnboardingViewModel Onboarding { get; }

    public string VersionLabel { get; } = $"v{ReadVersion()}";

    private static string ReadVersion()
    {
        var info = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var ver = info ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "?";
        int plus = ver.IndexOf('+');
        return plus >= 0 ? ver[..plus] : ver;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRealUser))]
    [NotifyPropertyChangedFor(nameof(FooterStatus))]
    private bool _isGuest = true;

    public bool IsRealUser => !IsGuest;

    public string FooterStatus => $"{VersionLabel} · {(IsGuest ? Resources.Strings.Nav_Footer_Guest : Resources.Strings.Nav_Footer_LoggedIn)}";

    [ObservableProperty] private bool _isSigningIn;
    [ObservableProperty] private string? _signInError;

    // Navigation callbacks wired by App.OnStartup.
    public Action? NavigateToHome { get; set; }
    public Action? NavigateToDownload { get; set; }
    public Action? NavigateToManage { get; set; }
    public Action? NavigateToBuilds { get; set; }
    public Action? NavigateToMode { get; set; }
    public Action? NavigateToFixes { get; set; }
    public Action? NavigateToPlugin { get; set; }
    public Action? NavigateToDownloads { get; set; }
    public Action? NavigateToSettings { get; set; }

    [RelayCommand]
    private void NavigateHome() => NavigateToHome?.Invoke();
    [RelayCommand]
    private void NavigateDownloadView() => NavigateToDownload?.Invoke();
    [RelayCommand]
    private void NavigateManagePage() => NavigateToManage?.Invoke();
    [RelayCommand]
    private void NavigateBuildsPage() => NavigateToBuilds?.Invoke();
    [RelayCommand]
    private void NavigateModePage() => NavigateToMode?.Invoke();
    [RelayCommand]
    private void NavigateFixesPage() => NavigateToFixes?.Invoke();
    [RelayCommand]
    private void NavigatePluginPage() => NavigateToPlugin?.Invoke();
    [RelayCommand]
    private void NavigateDownloadsPage() => NavigateToDownloads?.Invoke();
    [RelayCommand]
    private void NavigateSettingsPage() => NavigateToSettings?.Invoke();

    public MainViewModel(AuthService auth, SteamService steam, OnboardingViewModel onboarding, ToastService toast)
    {
        _auth = auth;
        _steam = steam;
        _toast = toast;
        Onboarding = onboarding;
        _pageResolver = _ => null;
        _auth.AuthStateChanged += () => IsGuest = _auth.IsGuest;
    }

    public async Task InitializeAsync()
    {
        await _auth.InitializeAsync();
        IsGuest = _auth.IsGuest;
    }

    [RelayCommand]
    private async Task SignInAsync()
    {
        if (IsSigningIn) return;
        IsSigningIn = true;
        SignInError = null;
        try
        {
            await _auth.SignInAsync();
        }
        catch (Exception ex)
        {
            SignInError = ex.Message;
        }
        finally
        {
            IsSigningIn = false;
        }
    }

    [RelayCommand]
    private void RestartSteam()
    {
        try
        {
            if (!_steam.RestartSteam())
                _toast.Show("Steam restart failed", _steam.LastKeySyncError ?? "Steam could not be started.", error: true);
        }
        catch (Exception ex)
        {
            _toast.Show("Steam restart failed", ex.Message, error: true);
        }
    }
}
