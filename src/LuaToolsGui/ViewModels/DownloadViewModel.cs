using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Models;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Downloads;

namespace LuaToolsGui.ViewModels;

public partial class SourceRowViewModel : ObservableObject
{
    private readonly DownloadViewModel _parent;

    public string Name { get; }
    public string DisplayName { get; }
    public string Status { get; }
    public string? DiscordUrl { get; }
    public bool NeedsKey { get; }

    public bool IsAvailable => Status == "available";
    public string StatusLabel => Status.ToUpperInvariant();

    public bool ShowStatus => Status != "unknown";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload))]
    private bool _isLocked;

    [ObservableProperty] private string? _statsText;
    [ObservableProperty] private bool _isSupporter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload))]
    private DownloadItem? _queueItem;

    public bool CanDownload => IsAvailable && !IsLocked && QueueItem?.IsActive != true;

    public SourceRowViewModel(DownloadViewModel parent, string name, string status)
    {
        _parent = parent;
        Name = name;
        Status = status;
        var meta = SourceMeta.Get(name);
        DisplayName = meta.DisplayName ?? name;
        DiscordUrl = meta.DiscordUrl;
        NeedsKey = meta.RequiresUserKey;
    }

    [RelayCommand]
    private async Task DownloadAsync() => await _parent.DownloadFromSourceAsync(this);

    [RelayCommand]
    private void OpenDiscord()
    {
        if (DiscordUrl is not null)
            Process.Start(new ProcessStartInfo(DiscordUrl) { UseShellExecute = true });
    }
}

public record DiffRow(string Title, string Meta, bool IsDlc, bool IsShared, string SteamDbUrl);

public record FeaturedItem(long AppId, string Name, string? Image);

public partial class DownloadViewModel : ObservableObject
{
    private static readonly HttpClient SearchImageHttp = AppHttp.Create(TimeSpan.FromSeconds(15));
    private readonly LuaToolsApiClient _api;
    private readonly SteamService _steam;
    private readonly HubcapService _hubcap;
    private readonly SettingsService _settings;
    private readonly AuthService _auth;
    private readonly ToastService _toast;
    private readonly LuaInstaller _installer;
    private readonly SteamAppListCache _appList;
    private readonly SteamAppInfoCache _appInfo;
    private readonly SteamDepotInfo _depotInfo;
    private readonly HardwareAppIdService _hardware;
    private readonly DownloadQueue _queue;
    private readonly ManifestJobFactory _jobs;
    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _detailsCts;

    private IReadOnlyDictionary<long, ContentDepot> _depotsById = new Dictionary<long, ContentDepot>();

    public Func<Task>? RequestSignIn { get; set; }

    public Action<long>? NavigateToGame { get; set; }

    public ObservableCollection<SteamSearchResult> SearchResults { get; } = [];
    public ObservableCollection<SourceRowViewModel> Sources { get; } = [];
    public ObservableCollection<DlcDepot> DlcDepots { get; } = [];

    public ObservableCollection<FeaturedItem> TopSellers { get; } = [];
    public ObservableCollection<FeaturedItem> NewReleases { get; } = [];

    public bool HasTopSellers => TopSellers.Count > 0;
    public bool HasNewReleases => NewReleases.Count > 0;

    public bool ShowFeatured =>
        (TopSellers.Count > 0 || NewReleases.Count > 0)
        && string.IsNullOrWhiteSpace(SearchText)
        && !HasDetails && !HasSources && !HasInstallResult;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFeatured))]
    private string _searchText = "";
    [ObservableProperty] private bool _isSearching;
    [ObservableProperty] private bool _isResultsOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetails))]
    [NotifyPropertyChangedFor(nameof(ShowFeatured))]
    [NotifyCanExecuteChangedFor(nameof(FetchCommand))]
    private GameDetails? _details;

    public bool HasDetails => Details is not null;
    public string GenresText => Details is null ? "" : string.Join(", ", Details.Genres);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FetchCommand))]
    private bool _isChecking;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSources))]
    [NotifyPropertyChangedFor(nameof(ShowFeatured))]
    private bool _sourcesLoaded;

    public bool HasSources => SourcesLoaded && Sources.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDlcInfo))]
    [NotifyPropertyChangedFor(nameof(DlcComplete))]
    [NotifyPropertyChangedFor(nameof(CanGenerateDlc))]
    private DlcInfo? _dlcInfo;

    public bool HasDlcInfo => DlcInfo is not null;
    public bool DlcComplete => DlcInfo?.MissingCount == 0;
    public bool CanGenerateDlc => DlcInfo is not null && (DlcInfo.HaveCount > 0 || DlcInfo.MissingCount == 0);

    public bool IsGenerating => DlcQueueItem?.IsActive == true;
    [ObservableProperty] private string? _error;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastDownload))]
    private DownloadedFile? _lastDownload;

    public bool HasLastDownload => LastDownload is not null;

    public DropInstallViewModel Drop { get; }

    private bool _silentInstall;

    public async Task ProtocolInstall(long appId, Action<string, bool>? onComplete = null)
    {
        _silentInstall = onComplete is not null;
        _lastEnqueued = null;
        FastFetch = true;
        _suppressSearch = true;
        SearchText = appId.ToString();
        _suppressSearch = false;
        ResetResults();
        IsResultsOpen = false;

        try
        {
            Details = await _api.GetDetailsAsync(appId.ToString());
            OnPropertyChanged(nameof(GenresText));
        }
        catch
        {
            onComplete?.Invoke(Resources.Strings.Add_Err_Generic, true);
            _silentInstall = false;
            return;
        }

        if (HasDetails)
            await FetchCommand.ExecuteAsync(null);

        if (onComplete is not null)
        {
            var item = _lastEnqueued;
            if (item is not null) await item.Completion;

            if (InstallStatus is not null)
                onComplete(InstallStatus, InstallFailed);
            else
                onComplete(Error ?? Resources.Strings.Add_Err_Generic, true);
            _silentInstall = false;
        }
    }

    private DownloadItem? _lastEnqueued;

    public async Task StartPluginAddAsync(long appId)
    {
        _silentInstall = true; // headless: no surfaced window to confirm an overwrite on
        _suppressSearch = true;
        SearchText = appId.ToString();
        _suppressSearch = false;
        ResetResults();
        IsResultsOpen = false;
        InstallStatus = null;
        Error = null;
        try
        {
            Details = await _api.GetDetailsAsync(appId.ToString());
            OnPropertyChanged(nameof(GenresText));
        }
        catch
        {
            Error = Resources.Strings.Add_Err_Generic;
            return;
        }
        if (HasDetails) await FetchCommand.ExecuteAsync(null);
    }

    public Task DownloadSourceByNameAsync(string name)
    {
        _silentInstall = true;
        var row = Sources.FirstOrDefault(s =>
            string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.DisplayName, name, StringComparison.OrdinalIgnoreCase));
        return row is null ? Task.CompletedTask : DownloadFromSourceAsync(row);
    }


    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInstallResult))]
    [NotifyPropertyChangedFor(nameof(ShowFeatured))]
    private string? _installStatus;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InstallBannerBackground))]
    [NotifyPropertyChangedFor(nameof(InstallBannerBorder))]
    [NotifyPropertyChangedFor(nameof(InstallBannerIcon))]
    private bool _installFailed;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InstallBannerBackground))]
    [NotifyPropertyChangedFor(nameof(InstallBannerBorder))]
    [NotifyPropertyChangedFor(nameof(InstallBannerIcon))]
    private bool _steamIntegrationWarning;
    [ObservableProperty] private bool _canRestartSteamForInstall;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanNativeInstall))]
    private bool _nativeInstallBusy;

    public bool CanNativeInstall => !NativeInstallBusy && _installedAppId is long id && id > 0 &&
        SlsNativeInstall.IsAvailable &&
        SlsNativeInstall.ImportedLuaPath(_steam, id) is not null;

    public bool CanInstallInSteam => _installedAppId is long id &&
        NativeSteamOperations.Url(NativeSteamOperations.Operation.Install, id) is not null;

    [RelayCommand]
    private void InstallInSteam()
    {
        if (_installedAppId is not long appId) return;
        string? uri = NativeSteamOperations.Url(NativeSteamOperations.Operation.Install, appId);
        if (uri is null) return;
        SteamService.OpenUrl(uri);
        InstallFailed = false;
        SteamIntegrationWarning = true;
        InstallStatus = NativeSteamOperations.InstallNote;
    }

    [RelayCommand]
    private async Task InstallNativeAsync()
    {
        if (!CanNativeInstall || _installedAppId is not long appId) return;
        NativeInstallBusy = true;
        InstallStatus = "LuaTools is registering depots with SLSsteam and requesting the Steam download…";
        try
        {
            var result = await SlsNativeInstall.RunAsync(appId, _steam, CancellationToken.None);
            InstallStatus = result.Message;
            InstallFailed = result.Phase == "failed";
            SteamIntegrationWarning = result.Phase == "staged";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            InstallFailed = true;
            InstallStatus = "LuaTools could not prepare the native install: " + ex.Message;
        }
        finally { NativeInstallBusy = false; }
    }
    private bool HasInstallWarning => InstallFailed || SteamIntegrationWarning;
    public Avalonia.Media.IBrush InstallBannerBackground => new Avalonia.Media.SolidColorBrush(
        Avalonia.Media.Color.Parse(HasInstallWarning ? "#19f59e0b" : "#1422c55e"));
    public Avalonia.Media.IBrush InstallBannerBorder => new Avalonia.Media.SolidColorBrush(
        Avalonia.Media.Color.Parse(HasInstallWarning ? "#66f59e0b" : "#4022c55e"));
    public Avalonia.Media.IBrush InstallBannerIcon => new Avalonia.Media.SolidColorBrush(
        Avalonia.Media.Color.Parse(HasInstallWarning ? "#f59e0b" : "#22c55e"));
    public bool HasInstallResult => InstallStatus is not null;

    private long? _installedAppId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiffAdded))]
    private List<DiffRow> _diffAdded = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiffRemoved))]
    private List<DiffRow> _diffRemoved = [];

    [ObservableProperty] private bool _isConfirmingOverwrite;
    [ObservableProperty] private string _confirmTitle = "";
    [ObservableProperty] private string? _confirmNoChanges;

    public bool HasDiffAdded => DiffAdded.Count > 0;
    public bool HasDiffRemoved => DiffRemoved.Count > 0;

    private TaskCompletionSource<bool>? _pendingConfirm;

    private readonly SemaphoreSlim _confirmGate = new(1, 1);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGenerating))]
    private DownloadItem? _dlcQueueItem;

    private bool _suppressSearch;
    private string? _fastFetchSource;

    [ObservableProperty] private bool _fastFetch;
    partial void OnFastFetchChanged(bool value) => _settings.FastFetch = value;

    public void SyncFastFetch() => FastFetch = _settings.FastFetch;

    public DownloadViewModel(LuaToolsApiClient api, SteamService steam, HubcapService hubcap, SettingsService settings,
        AuthService auth, ToastService toast, LuaInstaller installer,
        SteamAppListCache appList, SteamAppInfoCache appInfo, SteamDepotInfo depotInfo,
        HardwareAppIdService hardware, DropInstallViewModel drop,
        DownloadQueue queue, ManifestJobFactory jobs)
    {
        _api = api;
        _steam = steam;
        _hubcap = hubcap;
        _settings = settings;
        _auth = auth;
        _toast = toast;
        _installer = installer;
        _appList = appList;
        _appInfo = appInfo;
        _depotInfo = depotInfo;
        _hardware = hardware;
        _queue = queue;
        _jobs = jobs;
        Drop = drop;
        _fastFetch = settings.FastFetch;
    }

    public void SeedSearch(long appId)
    {
        _suppressSearch = true;
        SearchText = appId.ToString();
        _suppressSearch = false;

        ResetResults();
        Details = null;
        IsResultsOpen = false;
        _ = FetchDetailsDebouncedAsync(appId.ToString());
    }

    private async Task<bool> PromptSignInIfGuestAsync(string message)
    {
        if (!_auth.IsGuest) return false;
        Error = message;
        _toast.Show(Resources.Strings.Fixes_SignInRequired, message);
        if (RequestSignIn is not null) await RequestSignIn();
        return true;
    }


    partial void OnSearchTextChanged(string value)
    {
        if (_suppressSearch) return;

        ResetResults();
        Details = null;

        if (string.IsNullOrWhiteSpace(value))
            InstallStatus = null;

        string? appid = ExtractAppId(value);
        if (appid is not null)
        {
            IsResultsOpen = false;
            _ = FetchDetailsDebouncedAsync(appid);
            return;
        }

        _ = SearchDebouncedAsync(value);
    }

    private async Task SearchDebouncedAsync(string query)
    {
        _searchCts?.Cancel();
        var cts = _searchCts = new CancellationTokenSource();
        try
        {
            await Task.Delay(350, cts.Token);
            if (string.IsNullOrWhiteSpace(query) || query.Length > 100)
            {
                SearchResults.Clear();
                IsResultsOpen = false;
                return;
            }

            IsSearching = true;
            var results = await _api.SearchAsync(query.Trim(), cts.Token);
            if (cts.Token.IsCancellationRequested) return;

            SearchResults.Clear();
            foreach (var r in results)
            {
                if (_hardware.IsBlacklisted(r.AppId)) continue; // hide Steam hardware
                SearchResults.Add(r);
                _ = LoadSearchIconAsync(r, cts.Token);
            }
            IsResultsOpen = SearchResults.Count > 0;
        }
        catch (OperationCanceledException) { /* superseded by newer input */ }
        catch (ApiException ex) { Error = ex.Message; }
        catch { /* network hiccup during typing. Ignore */ }
        finally
        {
            if (_searchCts == cts) IsSearching = false;
        }
    }

    private static async Task LoadSearchIconAsync(SteamSearchResult result, CancellationToken ct)
    {
        if (!Uri.TryCreate(result.Icon, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return;
        try
        {
            byte[] bytes = await SearchImageHttp.GetByteArrayAsync(uri, ct);
            var image = await Task.Run(() =>
            {
                using var stream = new MemoryStream(bytes);
                return new Avalonia.Media.Imaging.Bitmap(stream);
            }, ct);
            LuaToolsGui.Platform.UiThread.Post(() =>
            {
                if (ct.IsCancellationRequested) image.Dispose();
                else result.Preview = image;
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception) { /* A missing Steam thumbnail should not break search. */ }
    }

    private async Task FetchDetailsDebouncedAsync(string appid)
    {
        _detailsCts?.Cancel();
        var cts = _detailsCts = new CancellationTokenSource();
        try
        {
            await Task.Delay(400, cts.Token);
            Details = await _api.GetDetailsAsync(appid, cts.Token);
            OnPropertyChanged(nameof(GenresText));
        }
        catch (OperationCanceledException) { }
        catch { Details = null; }
    }

    [RelayCommand]
    private async Task SelectResultAsync(SteamSearchResult result)
    {
        _suppressSearch = true;
        SearchText = result.Name;
        _suppressSearch = false;

        IsResultsOpen = false;
        ResetResults();

        _detailsCts?.Cancel();
        var cts = _detailsCts = new CancellationTokenSource();
        try
        {
            Details = await _api.GetDetailsAsync(result.AppId.ToString(), cts.Token);
            OnPropertyChanged(nameof(GenresText));
        }
        catch (OperationCanceledException) { }
        catch { Details = null; }
    }

    [RelayCommand]
    private async Task SelectFeaturedAsync(FeaturedItem item)
    {
        if (item is null) return;
        _suppressSearch = true;
        SearchText = item.Name;
        _suppressSearch = false;

        IsResultsOpen = false;
        ResetResults();

        _detailsCts?.Cancel();
        var cts = _detailsCts = new CancellationTokenSource();
        try
        {
            Details = await _api.GetDetailsAsync(item.AppId.ToString(), cts.Token);
            OnPropertyChanged(nameof(GenresText));
        }
        catch (OperationCanceledException) { }
        catch { Details = null; }
    }

    public async Task LoadFeaturedAsync()
    {
        if (TopSellers.Count > 0 || NewReleases.Count > 0) return; // already loaded
        await _hardware.EnsureFreshAsync(); // make sure the blacklist is current before filtering
        var (top, fresh) = await _api.GetFeaturedAsync();
        foreach (var i in top)
            if (!_hardware.IsBlacklisted(i.Id)) TopSellers.Add(new FeaturedItem(i.Id, i.Name, i.LargeCapsuleImage));
        foreach (var i in fresh)
            if (!_hardware.IsBlacklisted(i.Id)) NewReleases.Add(new FeaturedItem(i.Id, i.Name, i.LargeCapsuleImage));
        OnPropertyChanged(nameof(HasTopSellers));
        OnPropertyChanged(nameof(HasNewReleases));
        OnPropertyChanged(nameof(ShowFeatured));
    }

    [RelayCommand]
    private void CloseResults() => IsResultsOpen = false;


    private bool CanFetch() => HasDetails && !IsChecking;

    [RelayCommand(CanExecute = nameof(CanFetch))]
    private async Task FetchAsync()
    {
        if (Details is null) return;
        if (Details.IsDlc && await PromptSignInIfGuestAsync(Resources.Strings.Add_SignIn_Dlc)) return;
        ResetResults();
        IsChecking = true;
        try
        {
            if (Details.IsDlc)
            {
                if (Details.BaseAppId is null)
                {
                    Error = Resources.Strings.Add_Err_BaseGame;
                    return;
                }
                DlcInfo = await _api.GetDlcInfoAsync(Details.AppId.ToString(), Details.BaseAppId);
                DlcDepots.Clear();
                foreach (var d in DlcInfo?.Depots.OrderByDescending(d => d.Included) ?? Enumerable.Empty<DlcDepot>())
                    DlcDepots.Add(d);
            }
            else
            {
                var statuses = await _api.CheckSourcesAsync(Details.AppId.ToString());

                await AddHubcapSourceAsync(statuses, Details.AppId.ToString());

                foreach (var (name, status) in statuses.OrderByDescending(kv => SourceMeta.Get(kv.Key).RequiresUserKey ? 1 : 0))
                    Sources.Add(new SourceRowViewModel(this, name, status));

                await ApplyHubcapStateAsync();

                if (FastFetch)
                {
                    var best = Sources.FirstOrDefault(s => s.CanDownload);
                    if (best is null)
                    {
                        Error = Resources.Strings.Add_FastFetch_NoSource;
                        return;
                    }
                    _fastFetchSource = best.DisplayName;
                    await DownloadFromSourceAsync(best);
                }
                else
                {
                    SourcesLoaded = true;
                    await RefreshStandardUsageAsync();
                }
            }
        }
        catch (ApiException ex)
        {
            Error = ex.Message;
        }
        catch (Exception)
        {
            Error = Resources.Strings.Add_Err_Generic;
        }
        finally
        {
            IsChecking = false;
        }
    }

    private const string HubcapSourceName = "Sadie (Morrenus)";

    private async Task AddHubcapSourceAsync(Dictionary<string, string> statuses, string appid)
    {
        string? key = _settings.HubcapApiKey;
        if (string.IsNullOrEmpty(key))
        {
            statuses[HubcapSourceName] = "unknown";
            return;
        }

        var status = await _hubcap.CheckStatusAsync(key, appid);
        statuses[HubcapSourceName] = status?.ManifestFileExists == true ? "available" : "unavailable";
    }

    private async Task ApplyHubcapStateAsync()
    {
        var keyRows = Sources.Where(s => s.NeedsKey).ToList();
        if (keyRows.Count == 0) return;

        string? key = _settings.HubcapApiKey;
        if (string.IsNullOrEmpty(key))
        {
            foreach (var row in keyRows) row.IsLocked = true;
            return;
        }

        var stats = await _hubcap.GetStatsAsync(key);
        foreach (var row in keyRows)
        {
            row.IsLocked = stats?.CanMakeRequests != true;
            if (stats is not null)
                row.StatsText = $"{stats.DailyUsage}/{stats.DailyLimit}";
        }
    }

    public async Task RefreshStandardUsageAsync()
    {
        var standardRows = Sources.Where(s => !s.NeedsKey).ToList();
        if (standardRows.Count == 0) return;
        if (_auth.IsGuest) return;

        var usageTask = _api.GetStandardUsageAsync();
        var supporterTask = _api.GetSupporterStatusAsync();
        await Task.WhenAll(usageTask, supporterTask);

        var usage = usageTask.Result;
        bool isSupporter = supporterTask.Result?.IsSupporter == true;

        foreach (var row in standardRows)
        {
            row.IsSupporter = isSupporter;
            if (usage is null) continue;
            row.StatsText = isSupporter
                ? $"{usage.Used} / {Resources.Strings.Add_Unlimited}"
                : $"{usage.Used}/{usage.Limit}";
        }
    }


    public async Task<DownloadItem?> DownloadFromSourceAsync(SourceRowViewModel source)
    {
        if (Details is null) return null;

        bool hubcapWithKey = source.NeedsKey && !string.IsNullOrEmpty(_settings.HubcapApiKey);
        if (!hubcapWithKey && await PromptSignInIfGuestAsync(Resources.Strings.Add_SignIn_Download)) return null;

        Error = null;
        LastDownload = null;
        InstallStatus = null;

        long appId = Details.AppId;
        string gameName = Details.Name;
        bool needsKey = source.NeedsKey;

        var job = _jobs.CreateManifestJob(
            appId, gameName, source.Name, needsKey,
            confirm: _silentInstall ? null : (file, _, ct) => ConfirmOverwriteAsync(file, appId, gameName, ct),
            onFinished: (item, result) => OnManifestFinished(item, result, needsKey),
            onReveal: () => NavigateToGame?.Invoke(appId));

        var queued = _queue.Enqueue(job);
        source.QueueItem = queued;
        _lastEnqueued = queued;
        return queued;
    }

    [RelayCommand]
    private async Task GenerateDlcAsync()
    {
        if (Details?.BaseAppId is null) return;
        if (await PromptSignInIfGuestAsync(Resources.Strings.Add_SignIn_Download)) return;

        Error = null;
        LastDownload = null;
        InstallStatus = null;

        long appId = Details.AppId;
        var job = _jobs.CreateDlcJob(
            appId, Details.BaseAppId, Details.Name,
            onFinished: (item, result) => OnManifestFinished(item, result, needsKey: false),
            onReveal: () => NavigateToGame?.Invoke(appId));

        DlcQueueItem = _lastEnqueued = _queue.Enqueue(job);
    }

    private void OnManifestFinished(DownloadItem item, JobResult? result, bool needsKey)
    {
        _installedAppId = item.AppId; // the banner's "Reveal" target, even after the search is cleared
        OnPropertyChanged(nameof(CanNativeInstall));
        OnPropertyChanged(nameof(CanInstallInSteam));
        SteamIntegrationWarning = false;
        CanRestartSteamForInstall = false;

        if (result is null)
        {
            if (item.Status == DownloadStatus.Failed) Error = item.Message;
            else { InstallStatus = item.Message; InstallFailed = true; }
        }
        else
        {
            InstallFailed = !result.Ok;
            InstallStatus = result.Message;
            if (result.Ok && _fastFetchSource is not null)
            {
                InstallStatus += " " + string.Format(Resources.Strings.Add_FastFetch_Via, _fastFetchSource);
                _fastFetchSource = null;
            }
            if (result.Ok && OperatingSystem.IsLinux())
                _ = CheckSteamIntegrationAsync(item.AppId);
        }

        _ = needsKey ? ApplyHubcapStateAsync() : RefreshStandardUsageAsync();
    }

    private async Task CheckSteamIntegrationAsync(long appId)
    {
        if (!_steam.HasSlsSteam && !_steam.HasSteamFlipper)
        {
            SetSteamIntegrationNote(appId, Resources.Strings.Add_Steam_NotInstalled, warning: true);
            return;
        }

        SteamFlipperHealth state = SteamFlipperHealth.ManifestPending;
        for (int attempt = 0; attempt < 12; attempt++)
        {
            state = _steam.HasSlsSteam
                ? await SlsSteamHealthProbe.CheckAsync(appId)
                : await SteamFlipperHealthProbe.CheckAsync(appId);
            if (state != SteamFlipperHealth.ManifestPending) break;
            await Task.Delay(500);
        }
        string note = state switch
        {
            SteamFlipperHealth.NotRunning => Resources.Strings.Add_Steam_NotRunning,
            SteamFlipperHealth.ManifestPending => Resources.Strings.Add_Steam_ManifestPending,
            SteamFlipperHealth.InjectionFailed => Resources.Strings.Add_Steam_InjectionFailed,
            SteamFlipperHealth.LibraryRefreshUnavailable => Resources.Strings.Add_Steam_RefreshUnavailable,
            _ => Resources.Strings.Add_Steam_Ready,
        };
        LuaToolsGui.Platform.UiThread.Post(() => SetSteamIntegrationNote(appId, note,
            state != SteamFlipperHealth.Ready, state == SteamFlipperHealth.ManifestPending));
    }

    private void SetSteamIntegrationNote(long appId, string note, bool warning, bool canRestart = false)
    {
        if (_installedAppId != appId || InstallStatus is null) return;
        SteamIntegrationWarning = warning;
        CanRestartSteamForInstall = canRestart;
        InstallStatus += " " + note;
    }

    [RelayCommand]
    private async Task RestartSteamForInstall()
    {
        CanRestartSteamForInstall = false;
        try
        {
            bool started = await Task.Run(_steam.RestartSteam);
            if (!started) Error = _steam.LastKeySyncError ?? "Steam could not be restarted.";
        }
        catch (Exception ex) { Error = ex.Message; }
    }


    private async Task<bool> ConfirmOverwriteAsync(
        DownloadedFile file, long appId, string gameName, CancellationToken ct)
    {
        string? existing = _installer.ReadInstalledLua(appId);
        if (existing is null) return true;

        await _confirmGate.WaitAsync(ct);
        try
        {
            var oldLua = LuaFileParser.Parse(existing, appId);
            var newLua = ExtractLuaFromZip(file.FilePath, appId);
            if (newLua is null) return true; // can't diff (bare lua / unreadable zip) → just install

            var diff = LuaFileParser.Diff(oldLua, newLua);
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            await LuaToolsGui.Platform.UiThread.InvokeAsync(async () =>
            {
                await _appList.EnsureLoadedAsync();
                _depotsById = await BuildDepotLookupAsync(appId);
                DiffAdded = diff.Added.Select(ToDiffRow).ToList();
                DiffRemoved = diff.Removed.Select(ToDiffRow).ToList();
                ConfirmTitle = string.Format(Resources.Strings.Add_Confirm_Replace, gameName);
                ConfirmNoChanges = diff.HasChanges ? null : Resources.Strings.Add_Confirm_NoChanges;
                _pendingConfirm = tcs;
                IsConfirmingOverwrite = true;

                var unnamed = diff.Added.Concat(diff.Removed)
                    .Where(e => DiffDisplayName(e) is null)
                    .Select(e => e.Id).Distinct().ToList();
                if (unnamed.Count > 0)
                {
                    await Parallel.ForEachAsync(unnamed, new ParallelOptions { MaxDegreeOfParallelism = 4 },
                        async (id, _) => await _appInfo.ResolveAsync(id));
                    if (IsConfirmingOverwrite && ReferenceEquals(_pendingConfirm, tcs))
                    {
                        DiffAdded = diff.Added.Select(ToDiffRow).ToList();
                        DiffRemoved = diff.Removed.Select(ToDiffRow).ToList();
                    }
                }
            });

            await using var reg = ct.Register(() => tcs.TrySetResult(false));
            bool answer = await tcs.Task;

            await LuaToolsGui.Platform.UiThread.InvokeAsync(() =>
            {
                if (ReferenceEquals(_pendingConfirm, tcs))
                {
                    _pendingConfirm = null;
                    IsConfirmingOverwrite = false;
                }
            });
            return answer;
        }
        finally
        {
            _confirmGate.Release();
        }
    }

    [RelayCommand]
    private void ConfirmOverwrite()
    {
        IsConfirmingOverwrite = false;
        _pendingConfirm?.TrySetResult(true);
    }

    [RelayCommand]
    private void CancelOverwrite()
    {
        IsConfirmingOverwrite = false;
        _pendingConfirm?.TrySetResult(false);
    }

    private async Task<IReadOnlyDictionary<long, ContentDepot>> BuildDepotLookupAsync(long appId)
    {
        var map = new Dictionary<long, ContentDepot>();
        var info = await _depotInfo.GetAsync(appId);
        if (info is null) return map;
        foreach (var d in info.Depots)
        {
            map[d.Id] = d;
            if (d.DlcAppId is { } dlc) map[dlc] = d;
        }
        return map;
    }

    private string? DiffDisplayName(LuaEntry e)
    {
        var d = _depotsById.GetValueOrDefault(e.Id);
        if (d?.DlcAppId is { } dlc)
        {
            string? steamName = _appList.GetName(dlc) ?? _appInfo.GetCached(dlc)?.Name;
            if (steamName is not null) return steamName;
        }
        return _appList.GetName(e.Id) ?? _appInfo.GetCached(e.Id)?.Name ?? e.Comment;
    }

    private DiffRow ToDiffRow(LuaEntry e)
    {
        var d = _depotsById.GetValueOrDefault(e.Id);
        bool isDlc = d?.IsDlc ?? false;
        bool isShared = d?.IsShared ?? false;

        string title = DiffDisplayName(e)
            ?? (isDlc ? string.Format(Resources.Strings.Manage_DlcName, d!.DlcAppId)
                : isShared ? Resources.Strings.Manage_SharedDepot
                : e.HasKey ? Resources.Strings.Manage_Depot
                : string.Format(Resources.Strings.Manage_DlcName, e.Id));

        var meta = new List<string> { e.Id.ToString() };
        if (d is { Size: > 0 }) meta.Add(FormatSize(d.Size));
        if (!string.IsNullOrWhiteSpace(d?.Os)) meta.Add(PrettyOs(d!.Os!));
        if (!string.IsNullOrWhiteSpace(d?.Language)) meta.Add(d!.Language!);

        string url = d?.DlcAppId is { } dlcId
            ? $"https://steamdb.info/app/{dlcId}/"
            : $"https://steamdb.info/depot/{e.Id}/";

        return new DiffRow(title, string.Join("  ·  ", meta), isDlc, isShared, url);
    }

    [RelayCommand]
    private static void OpenSteamDb(DiffRow row) => SteamService.OpenUrl(row.SteamDbUrl);

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "";
        double gb = bytes / 1024d / 1024d / 1024d;
        if (gb >= 1) return $"{gb:0.##} GB";
        return $"{bytes / 1024d / 1024d:0.#} MB";
    }

    private static string PrettyOs(string os) => os switch
    {
        "windows" => "Windows",
        "macos" or "macosx" => "macOS",
        "linux" => "Linux",
        _ => os
    };

    private static LuaContents? ExtractLuaFromZip(string zipPath, long appId)
    {
        try
        {
            if (!ManifestJobFactory.IsZip(zipPath)) return LuaFileParser.Parse(zipPath, appId);

            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var luaEntry = archive.Entries.FirstOrDefault(e =>
                e.Name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase));
            if (luaEntry is null) return null;

            string tmp = Path.Combine(Path.GetTempPath(), $"luatools_diff_{appId}_{Guid.NewGuid():N}.lua");
            luaEntry.ExtractToFile(tmp, overwrite: true);
            try { return LuaFileParser.Parse(tmp, appId); }
            finally { try { File.Delete(tmp); } catch { /* temp cleanup best-effort */ } }
        }
        catch { return null; }
    }

    [RelayCommand]
    private void RevealInstalled()
    {
        if ((_installedAppId ?? Details?.AppId) is { } appId) NavigateToGame?.Invoke(appId);
    }


    private void ResetResults()
    {
        Sources.Clear();
        SourcesLoaded = false;
        DlcInfo = null;
        DlcDepots.Clear();
        Error = null;
        LastDownload = null;
        _fastFetchSource = null;
    }

    private static string? ExtractAppId(string input)
    {
        string trimmed = input.Trim();
        if (Regex.IsMatch(trimmed, @"^\d{5,}$")) return trimmed;
        var m = Regex.Match(trimmed, @"/app/(\d+)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }
}
