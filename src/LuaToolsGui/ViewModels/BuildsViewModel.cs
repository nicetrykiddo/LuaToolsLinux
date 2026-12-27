using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Downloads;

namespace LuaToolsGui.ViewModels;

public record DepotRow(
    long Id, string Title, string Meta, bool IsDlc, bool IsShared, string SteamDbUrl,
    string? ManifestId, string? CommentedManifestId, string? PublicManifestId,
    bool IsInLua = false, bool IsEnabled = false, bool CanToggle = false, bool IsBaseApp = false)
{
    public bool IsLocked => ManifestId is not null;

    public bool CanLock => CanToggle && (ManifestId is not null || CommentedManifestId is not null);

    public bool CanEnable => CanToggle && !IsBaseApp;

    public long ToggleId { get; init; }

    public long Size { get; init; }

    public string? Os { get; init; }

    public string? Language { get; init; }

    public long? FromAppId { get; init; }

    public long LuaSize { get; init; }

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        string q = query.Trim();

        bool Has(string? s) => s is not null && s.Contains(q, StringComparison.OrdinalIgnoreCase);

        return Has(Title)
            || Has(Meta)
            || Has(Id.ToString())
            || Has(ToggleId.ToString())
            || Has(ManifestId)
            || Has(CommentedManifestId)
            || (IsDlc && Has("DLC"))
            || (IsShared && Has(Resources.Strings.Confirm_Shared));
    }

    public string? ManifestLabel =>
        ManifestId is not null ? string.Format(Resources.Strings.Builds_Manifest, ManifestId)
        : CommentedManifestId is not null
            ? string.Format(Resources.Strings.Builds_Manifest, CommentedManifestId) +
              "  ·  " + Resources.Strings.Builds_PinDisabled
            : null;

    public bool HasManifest => ManifestLabel is not null;

    public bool IsPinActive => ManifestId is not null;

    internal string? DownloadManifestId => ManifestId ?? PublicManifestId ?? CommentedManifestId;

    public string? OutdatedLabel =>
        ManifestId is not null && PublicManifestId is not null && ManifestId != PublicManifestId
            ? string.Format(Resources.Strings.Builds_ManifestLatest, PublicManifestId)
            : null;

    public bool IsOutdated => OutdatedLabel is not null;
}

public partial class VariantRowViewModel : ObservableObject
{
    public LuaVariant Variant { get; }

    public string Hash => Variant.Hash;
    public string? BuildId => Variant.BuildId;

    [ObservableProperty] private bool _isActive;

    public bool HasPendingEdit { get; init; }

    public string Label => Variant.DisplayLabel;

    public string Meta
    {
        get
        {
            var parts = new List<string>
            {
                string.Format(Resources.Strings.Builds_Meta_Depots, Variant.DepotCount, Variant.DlcCount),
                Variant.IsPinned ? Resources.Strings.Builds_Pinned : Resources.Strings.Builds_AutoUpdating,
            };
            if (Variant.BuildId is { } id && !string.IsNullOrWhiteSpace(Variant.Label))
                parts.Add(string.Format(Resources.Strings.Builds_Variant_Build, id));
            if (!string.IsNullOrWhiteSpace(Variant.Source))
                parts.Add(string.Format(Resources.Strings.Builds_Source, Variant.Source));
            if (HasPendingEdit) parts.Add(Resources.Strings.Builds_Meta_Unsaved);
            return string.Join("  ·  ", parts);
        }
    }

    public VariantRowViewModel(LuaVariant variant) => Variant = variant;
}

public partial class BuildsViewModel : PagedListViewModel<LuaTileViewModel>
{
    private readonly SteamService _steam;
    private readonly LuaVault _vault;
    private readonly SteamAppListCache _appList;
    private readonly SteamAppInfoCache _appInfo;
    private readonly CoverCache _covers;
    private readonly SteamDepotInfo _depotInfo;
    private readonly ToastService _toast;
    private readonly SettingsService _settings;

    private List<LuaTileViewModel> _allGames = [];

    private long _depotLoadToken;
    private long _resolvedDepotLoadToken;

    private readonly DepotDownloaderService _depotTool;
    private readonly DownloadQueue _queue;
    private readonly ManifestJobFactory _jobs;
    private readonly SteamInstallCoordinator _steamInstaller;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInstallInSteam), nameof(InstallSteamLabel))]
    private bool _installingInSteam;

    public bool CanInstallInSteam => HasSelection && !IsSelectMode && !InstallingInSteam;
    public string InstallSteamLabel => InstallingInSteam ? "Starting Steam install…" : "Install via Steam";

    // Do not redirect a normal working Steam install. Only fall back when
    // the last completed update explicitly mounted zero game depots.
    internal static bool ShouldOfferRawDepotDownload(string? steamContentWarning) =>
        !string.IsNullOrEmpty(steamContentWarning) &&
        steamContentWarning.Contains("0 game depots", StringComparison.Ordinal);

    [ObservableProperty] private string? _steamContentWarning;

    private void RefreshSteamContentWarning() =>
        SteamContentWarning = ActiveGame is { } game
            ? SteamContentHealth.Diagnose(_steam.EffectivePath, game.AppId) : null;

    public BuildsViewModel(SteamService steam, LuaVault vault, SteamAppListCache appList,
        SteamAppInfoCache appInfo, CoverCache covers, SteamDepotInfo depotInfo, ToastService toast,
        SettingsService settings, DepotDownloaderService depotTool, DownloadQueue queue,
        ManifestJobFactory jobs, SteamInstallCoordinator steamInstaller)
    {
        _depotTool = depotTool;
        _queue = queue;
        _jobs = jobs;
        _steamInstaller = steamInstaller;
        _steam = steam;
        _vault = vault;
        _appList = appList;
        _appInfo = appInfo;
        _covers = covers;
        _depotInfo = depotInfo;
        _toast = toast;
        _settings = settings;

        PageSizeOptions.Clear();
        foreach (string option in new[] { "10", "17", "25", "50", AllPages }) PageSizeOptions.Add(option);

        InitPageSize(settings.BuildsPageSize);

        if (!PageSizeOptions.Contains(SelectedPageSize)) SelectedPageSize = "10";

        _vault.VaultChanged += appId => OnUi(() =>
        {
            if (ActiveGame?.AppId == appId && !IsEditing && !IsRenaming)
                RefreshVariants(useExistingFiles: true);
        });
    }

    protected override void SavePageSizeSetting(int size) => _settings.BuildsPageSize = size;


    [ObservableProperty] private string _searchText = "";
    partial void OnSearchTextChanged(string value) => ApplyGameFilter();

    [ObservableProperty] private LuaTileViewModel? _selectedGame;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(CanInstallInSteam))]
    private LuaTileViewModel? _activeGame;

    public bool HasSelection => ActiveGame is not null;

    [RelayCommand]
    private async Task InstallInSteamAsync()
    {
        if (!CanInstallInSteam || ActiveGame is not { } game) return;
        if (_queue.FindActive("depot:" + game.AppId) is not null)
        {
            _toast.Show("Install in Steam", "A depot download for this game is already running. Finish or cancel it first.");
            return;
        }
        if (SelectedVariant is { IsActive: false })
        {
            _toast.Show("Install in Steam",
                "Apply the selected build before installing. Steam reads the active Lua, not an inactive preset.");
            return;
        }

        // Steam's install API can report success while mounting zero depots
        // (for example when its ownership ticket is denied). In that case
        // don't ask Steam to repeat a known no-content install. The user's
        // existing raw-depot download flow fetches the selected depot files
        // independently and lets them verify size/location before confirming.
        if (ShouldOfferRawDepotDownload(SteamContentHealth.Diagnose(_steam.EffectivePath, game.AppId)))
        {
            if (CanStartDepotDownload)
            {
                StartDepotDownload();
                _toast.Show("Steam installed no game files",
                    "Select the Windows game and language depots, then confirm Download. " +
                    "Raw depot files are saved to your chosen folder; they are not a native Steam installation.");
            }
            else
                _toast.Show("Steam installed no game files",
                    "The raw depot list isn't ready yet. Wait for depot data to load or click Refresh, " +
                    "then use Download game files.", error: true);
            return;
        }

        InstallingInSteam = true;
        try
        {
            string? luaPath = _vault.LivePath(game.AppId);
            LuaContents? lua = luaPath is null ? null : LuaFileParser.Parse(luaPath, game.AppId);
            if (lua is null || lua.BaseAppId != game.AppId)
            {
                _toast.Show("Install in Steam",
                    "The game has no valid active Lua. Import it before requesting installation.",
                    error: true);
                return;
            }
            var result = await _steamInstaller.StartAsync(game.AppId, lua.ActivePins);
            RefreshSteamContentWarning();
            string? contentWarning = SteamContentWarning;
            _toast.Show("Install in Steam", contentWarning is null ? result.Message : contentWarning,
                error: !result.Acknowledged || contentWarning is not null);
        }
        catch (Exception ex)
        {
            _toast.Show("Install in Steam", ex.Message, error: true);
        }
        finally { InstallingInSteam = false; }
    }

    partial void OnSelectedGameChanged(LuaTileViewModel? value)
    {
        if (value is null) return; // a page change, not a deselection. Keep showing the current game
        ActiveGame = value;
    }

    partial void OnActiveGameChanged(LuaTileViewModel? oldValue, LuaTileViewModel? newValue)
    {
        CancelEdit();
        IsRenaming = false;
        DepotSearchText = "";
        RefreshVariants();
        RefreshSteamContentWarning();
        if (oldValue?.AppId != newValue?.AppId)
            ClearBuildHistory();
    }

    private Task? _loading;

    public Task LoadAsync(bool keepSelection = false)
    {
        if (_loading is { IsCompleted: false }) return _loading;
        return _loading = LoadCoreAsync(keepSelection);
    }

    private async Task LoadCoreAsync(bool keepSelection)
    {
        IsLoading = true;
        try
        {
            string? dir = _steam.StPlugInDir;
            if (dir is null || !Directory.Exists(dir))
            {
                _allGames = [];
                EmptyMessage = dir is null
                    ? Resources.Strings.Manage_Empty_NoSteam
                    : Resources.Strings.Manage_Empty_NoLuas;
                ApplyGameFilter();
                return;
            }

            await _appList.EnsureLoadedAsync();

            var games = await Task.Run(() =>
            {
                var installed = LuaInstaller.EnumerateInstalled(dir).ToDictionary(f => f.AppId, f => f.Path);
                var appIds = new HashSet<long>(installed.Keys);
                foreach (var (appId, _, _) in _vault.EnumerateLooseBuildLuas()) appIds.Add(appId);

                return appIds
                    .Select(appId =>
                    {
                        string path = installed.TryGetValue(appId, out var p) ? p : Path.Combine(dir, $"{appId}.lua");
                        string? name = _appList.GetName(appId) ?? _appInfo.GetCached(appId)?.Name;
                        var added = File.Exists(path) ? File.GetLastWriteTime(path) : DateTime.MinValue;
                        return new LuaTileViewModel(appId, path, added,
                            name ?? string.Format(Resources.Strings.Common_AppFallback, appId), name is null);
                    })
                    .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            });

            if (keepSelection)
            {
                var previous = _allGames.ToDictionary(game => game.AppId);
                for (int i = 0; i < games.Count; i++)
                {
                    var fresh = games[i];
                    if (previous.TryGetValue(fresh.AppId, out var old) && old.FilePath == fresh.FilePath)
                        games[i] = old;
                }
            }
            _allGames = games;
            EmptyMessage = Resources.Strings.Manage_Empty_NoLuas;
            ApplyGameFilter(resetPage: !keepSelection);
            await RefreshBadgesAsync();

            if (ActiveGame is { } prev)
            {
                ActiveGame = _allGames.FirstOrDefault(g => g.AppId == prev.AppId);
                SelectedGame = Items.FirstOrDefault(g => g.AppId == prev.AppId);
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ApplyGameFilter(bool resetPage = true)
    {
        string q = SearchText.Trim();
        SetFiltered(string.IsNullOrEmpty(q) ? _allGames : _allGames.Where(g => g.Matches(q)).ToList(), resetPage);
    }

    private async Task RefreshBadgesAsync()
    {
        var games = _allGames.ToList();
        var badges = await Task.Run(() => games.ToDictionary(g => g.AppId, g => BadgeFor(g.AppId)));
        foreach (var g in games)
            if (badges.TryGetValue(g.AppId, out string? badge)) g.VariantBadge = badge;
    }

    private string? BadgeFor(long appId)
    {
        if (!_vault.HasVariants(appId)) return null;      // nothing captured for this game yet
        string? activeHash = _vault.GetActiveHash(appId);
        if (activeHash is null) return null;              // no live lua (a stored build that isn't applied)

        return _vault.GetVariants(appId).FirstOrDefault(v => v.Hash == activeHash)?.DisplayLabel;
    }

    public async Task SelectAppAsync(long appId)
    {
        var game = _allGames.FirstOrDefault(g => g.AppId == appId);
        if (game is null)
        {
            await LoadAsync();
            game = _allGames.FirstOrDefault(g => g.AppId == appId);
        }
        if (game is null)
        {
            _toast.Show(Resources.Strings.Manage_Toast_NotFound_Title,
                Resources.Strings.Manage_Toast_NotFound_Body, error: true);
            return;
        }

        if (!_filtered.Contains(game)) { SearchText = ""; ApplyGameFilter(); }

        int index = _filtered.IndexOf(game);
        if (index >= 0 && PageSize > 0) CurrentPage = index / PageSize + 1;

        ActiveGame = game;                                             // drives the right-hand panel
        SelectedGame = Items.FirstOrDefault(g => g.AppId == appId);    // highlights the row
    }

    public void ResolveGame(LuaTileViewModel game) => _ = game.EnsureResolvedAsync(_appInfo, _covers);

    public Action<long>? NavigateToManage { get; set; }

    [RelayCommand]
    private void OpenInManage()
    {
        if (ActiveGame is { } game) NavigateToManage?.Invoke(game.AppId);
    }

    [RelayCommand]
    private Task Refresh()
    {
        if (ActiveGame is { } game) _depotInfo.Invalidate(game.AppId);
        RefreshSteamContentWarning();
        return LoadAsync();
    }


    public ObservableCollection<VariantRowViewModel> Variants { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    [NotifyPropertyChangedFor(nameof(CanDelete))]
    [NotifyPropertyChangedFor(nameof(CanRename))]
    private VariantRowViewModel? _selectedVariant;

    private bool _suppressDepotReload;

    partial void OnSelectedVariantChanged(VariantRowViewModel? value)
    {
        IsRenaming = false;
        if (!_suppressDepotReload && !_refreshingVariants) _ = LoadDepotsAsync();
    }

    private bool SelectionDescribesLive => SelectedVariant is null or { IsActive: true };

    public bool CanApply => SelectedVariant is { IsActive: false };
    public bool CanDelete => SelectedVariant is { IsActive: false };
    public bool CanRename => SelectedVariant is not null;

    [ObservableProperty] private string? _latestBuildLabel;

    private readonly SteamBuildHistory _buildHistory = new();
    private CancellationTokenSource? _buildHistoryRequest;
    public ObservableCollection<SteamBuildHistory.Build> HistoricalBuilds { get; } = [];
    [ObservableProperty] private string? _historyMessage;
    [ObservableProperty] private bool _historyLoading;

    private void ClearBuildHistory()
    {
        _buildHistoryRequest?.Cancel();
        _buildHistoryRequest = null;
        HistoricalBuilds.Clear();
        HistoryMessage = null;
        HistoryLoading = false;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadBuildHistoryAsync()
    {
        if (ActiveGame is not { } game || HistoryLoading) return;
        long appId = game.AppId;
        using var request = new CancellationTokenSource();
        _buildHistoryRequest = request;
        HistoryLoading = true;
        HistoryMessage = "Loading recent SteamDB build records…";
        try
        {
            var history = await _buildHistory.GetAsync(appId, request.Token);
            OnUi(() =>
            {
                if (_buildHistoryRequest != request || ActiveGame?.AppId != appId) return;
                HistoricalBuilds.Clear();
                foreach (var build in history.Builds) HistoricalBuilds.Add(build);
                HistoryMessage = history.Error ?? SteamBuildHistory.RecentRecordsMessage;
            });
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            OnUi(() =>
            {
                if (_buildHistoryRequest != request) return;
                _buildHistoryRequest = null;
                HistoryLoading = false;
            });
        }
    }

    [RelayCommand]
    private void OpenFullBuildHistory()
    {
        if (ActiveGame is { } game)
            SteamService.OpenUrl(SteamBuildHistory.HistoryUrl(game.AppId));
    }

    [RelayCommand]
    private static void OpenHistoryBuild(SteamBuildHistory.Build? build)
    {
        if (build is not null) SteamService.OpenUrl(build.Url);
    }

    private bool _refreshingVariants;

    internal void RefreshExternalApp()
    {
        if (IsEditing || IsRenaming)
        {
            _toast.Show(Resources.Strings.Builds_Title,
                "Steam changed this game while an editor is open. Review your draft before saving.");
            return;
        }
        RefreshVariants(useExistingFiles: true);
    }

    private void RefreshVariants(bool useExistingFiles = false, bool appLocked = false)
    {
        if (_refreshingVariants) return;
        using var gate = useExistingFiles || appLocked || ActiveGame is null
            ? null : SharedDownloadLock.TryAcquireApp(ActiveGame.AppId);
        _refreshingVariants = true;
        try { RefreshVariantsCore(useExistingFiles || (!appLocked && gate is null)); }
        finally { _refreshingVariants = false; }
        if (!_suppressDepotReload) _ = LoadDepotsAsync();
    }

    private void RefreshVariantsCore(bool useExistingFiles)
    {
        string? selectedHash = useExistingFiles ? SelectedVariant?.Variant.Hash : null;
        Variants.Clear();
        SelectedVariant = null;

        if (ActiveGame is not { } game) return;

        if (!useExistingFiles)
        {
            _vault.SyncDefaultFromLive(game.AppId);
            _vault.AdoptLooseBuildLuas(game.AppId);
            _vault.ApplyBuildIfNothingLive(game.AppId);
        }

        string? liveHash = _vault.GetActiveHash(game.AppId);
        var stored = _vault.GetVariants(game.AppId);

        string? editBase = _vault.GetEditBase(game.AppId);
        string? activeHash = ResolveActiveHash(liveHash, stored, editBase);
        string? pendingHash = activeHash != liveHash ? activeHash : null;

        if (!useExistingFiles && pendingHash is null && editBase is not null) _vault.SetEditBase(game.AppId, null);

        foreach (var v in stored)
            Variants.Add(new VariantRowViewModel(v)
            {
                IsActive = v.Hash == activeHash,
                HasPendingEdit = v.Hash == pendingHash,
            });

        SelectedVariant = Variants.FirstOrDefault(v => v.Variant.Hash == selectedHash)
            ?? Variants.FirstOrDefault(v => v.IsActive) ?? Variants.FirstOrDefault();

        string? badge = BadgeFor(game.AppId);
        foreach (var g in _allGames.Where(g => g.AppId == game.AppId)) g.VariantBadge = badge;

        OnPropertyChanged(nameof(EditBaseVariant));
        OnPropertyChanged(nameof(HasEditBase));
        OnPropertyChanged(nameof(SaveInPlaceLabel));
    }

    internal static string? ResolveActiveHash(
        string? liveHash, IReadOnlyList<LuaVariant> stored, string? editBase)
    {
        if (liveHash is null) return null;                              // nothing installed
        if (stored.Any(v => v.Hash == liveHash)) return liveHash;       // ordinary case

        return editBase is not null && stored.Any(v => v.Hash == editBase) ? editBase : liveHash;
    }

    [RelayCommand]
    private void Apply()
    {
        if (ActiveGame is not { } game || SelectedVariant?.Variant is not { } variant) return;

        using var gate = TryBeginAppWrite(game.AppId);
        if (gate is null) return;
        if (!_vault.Apply(game.AppId, variant))
        {
            _toast.Show(Resources.Strings.Builds_Title, Resources.Strings.Builds_Apply_Failed, error: true);
            return;
        }

        RefreshVariants(appLocked: true);
        _toast.Show(Resources.Strings.Builds_Title,
            string.Format(Resources.Strings.Builds_Apply_Done, variant.DisplayLabel));
    }

    [RelayCommand]
    private void DeleteVariant()
    {
        if (ActiveGame is not { } game || SelectedVariant?.Variant is not { } variant) return;

        var result = LuaToolsGui.Platform.MsgBox.Confirm(
            string.Format(Resources.Strings.Builds_Delete_Body, variant.DisplayLabel),
            Resources.Strings.Builds_Delete_Title);
        if (!result) return;

        using var gate = TryBeginAppWrite(game.AppId);
        if (gate is null) return;
        if (_vault.Delete(game.AppId, variant.Hash)) RefreshVariants(appLocked: true);
    }


    [ObservableProperty] private bool _isRenaming;
    [ObservableProperty] private string _renameText = "";

    [RelayCommand]
    private void StartRename()
    {
        if (SelectedVariant?.Variant is not { } v) return;
        RenameText = v.Label ?? v.DisplayLabel;
        IsRenaming = true;
    }

    [RelayCommand]
    private void CommitRename()
    {
        if (ActiveGame is { } game && SelectedVariant?.Variant is { } v)
        {
            using var gate = TryBeginAppWrite(game.AppId);
            if (gate is null) return;
            var current = _vault.GetVariants(game.AppId).FirstOrDefault(variant => variant.Hash == v.Hash);
            if (current is null || current.Label != v.Label)
            {
                ShowEditConflict();
                return;
            }
            _vault.Rename(game.AppId, v.Hash, RenameText);
        }
        IsRenaming = false;
        RefreshVariants();
    }

    [RelayCommand]
    private void CancelRename()
    {
        IsRenaming = false;
        RefreshVariants(useExistingFiles: true);
    }


    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private string _editorText = "";
    private string? _editorOriginal;

    [RelayCommand]
    private void Edit()
    {
        if (ActiveGame is not { } game) return;
        EditorText = _editorOriginal = _vault.ReadLiveText(game.AppId);
        IsEditing = true;
    }

    [RelayCommand]
    private void CancelEdit()
    {
        IsEditing = false;
        EditorText = "";
        _editorOriginal = null;
    }

    [RelayCommand]
    private void SaveEdit()
    {
        if (ActiveGame is not { } game) return;
        using var gate = TryBeginAppWrite(game.AppId);
        if (gate is null) return;
        if (_editorOriginal != _vault.ReadLiveText(game.AppId))
        {
            ShowEditConflict();
            return;
        }

        RememberEditBase(game.AppId);
        if (!_vault.WriteLive(game.AppId, EditorText))
        {
            _toast.Show(Resources.Strings.Builds_Title, Resources.Strings.Builds_Save_Failed, error: true);
            return;
        }

        IsEditing = false;
        SaveInPlace(game.AppId);
    }

    private FileStream? TryBeginAppWrite(long appId)
    {
        var gate = SharedDownloadLock.TryAcquireApp(appId);
        if (gate is null)
            _toast.Show(Resources.Strings.Builds_Title,
                "LuaTools could not lock this game for editing. Wait for the current operation and try again.",
                error: true);
        return gate;
    }

    private void ShowEditConflict() => _toast.Show(Resources.Strings.Builds_Title,
        "This item changed in Steam. Copy your draft, then close and reopen the editor before saving.",
        error: true);

    [RelayCommand]
    private void SaveInPlace()
    {
        if (ActiveGame is not { } game) return;

        using var gate = TryBeginAppWrite(game.AppId);
        if (gate is null) return;
        SaveInPlace(game.AppId);
    }

    private void SaveInPlace(long appId)
    {
        string? baseHash = _vault.GetEditBase(appId);
        if (baseHash is null) { _vault.SyncDefaultFromLive(appId); return; }

        LuaVariant? updated;
        _suppressDepotReload = true;
        try
        {
            updated = _vault.UpdateVariant(appId, baseHash, _vault.ReadLiveText(appId));
            if (updated is not null)
            {
                RefreshVariants(appLocked: true);
                SelectedVariant = Variants.FirstOrDefault(v => v.Hash == updated.Hash) ?? SelectedVariant;
            }
        }
        finally { _suppressDepotReload = false; }

        if (updated is null) { SaveAsPreset(appId); return; } // base vanished. Don't lose the edit

        _ = LoadDepotsAsync(quiet: true);
        _toast.Show(Resources.Strings.Builds_Title,
            string.Format(Resources.Strings.Builds_Save_Updated, updated.DisplayLabel));
    }

    public LuaVariant? EditBaseVariant =>
        ActiveGame is { } g && _vault.GetEditBase(g.AppId) is { } h
            ? _vault.GetVariants(g.AppId).FirstOrDefault(v => v.Hash == h)
            : null;

    public bool HasEditBase => EditBaseVariant is not null;

    public string SaveInPlaceLabel => EditBaseVariant is { } v
        ? string.Format(Resources.Strings.Builds_Action_SaveTo, v.DisplayLabel)
        : Resources.Strings.Builds_Action_SaveAsPreset;

    [RelayCommand]
    private void SaveAsPreset()
    {
        if (ActiveGame is not { } game) return;

        using var gate = TryBeginAppWrite(game.AppId);
        if (gate is null) return;
        SaveAsPreset(game.AppId);
    }

    private void SaveAsPreset(long appId)
    {
        string text = IsEditing ? EditorText : _vault.ReadLiveText(appId);
        if (string.IsNullOrWhiteSpace(text)) return;

        var saved = _vault.SaveText(appId, text, null);
        if (saved is null)
        {
            _toast.Show(Resources.Strings.Builds_Title, Resources.Strings.Builds_Save_Failed, error: true);
            return;
        }

        IsEditing = false;
        RefreshVariants(appLocked: true);
        SelectedVariant = Variants.FirstOrDefault(v => v.Hash == saved.Hash) ?? SelectedVariant;
        _toast.Show(Resources.Strings.Builds_Title, Resources.Strings.Builds_Preset_Saved);
    }


    public partial class DepotPickRow : ObservableObject
    {
        public required long DepotId { get; init; }
        public required string Title { get; init; }
        public required string Meta { get; init; }
        public required long Size { get; init; }
        public string? ManifestId { get; init; }

        public string? ManifestLabel => ManifestId is { } id
            ? string.Format(Resources.Strings.Builds_Manifest, id)
            : null;

        public string? ManifestPath { get; init; }

        public bool NeedsFetch => ManifestPath is null;

        public string? BlockReason { get; init; }

        public bool CanDownload => BlockReason is null;

        public string? Os { get; init; }

        public string? Language { get; init; }

        public bool IsOtherPlatform =>
            Os is { Length: > 0 } && !Os.Contains("windows", StringComparison.OrdinalIgnoreCase);

        public bool IsShared => FromAppId is not null;

        public bool IsDlc { get; init; }

        public long? FromAppId { get; init; }

        [ObservableProperty] private bool _isSelected;
    }


    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBrowseMode), nameof(CanInstallInSteam))]
    private bool _isSelectMode;

    public bool IsBrowseMode => !IsSelectMode;

    private (long AppId, string? Hash, bool Live)? _depotPickerTarget;
    private LuaContents? _loadedDepotLua;
    private IReadOnlyDictionary<long, string>? _depotPickerKeys;

    private (long AppId, string? Hash, bool Live)? CurrentDepotTarget =>
        ActiveGame is { } game ? (game.AppId, SelectedVariant?.Hash, SelectionDescribesLive) : null;

    public bool CanStartDepotDownload =>
        HasSelection && _resolvedDepotLoadToken == _depotLoadToken && _allInLua.Count > 0;

    [ObservableProperty] private IReadOnlyList<DepotPickRow> _depotPicks = [];

    public string DownloadConfirmLabel => string.Format(
        Resources.Strings.Builds_Select_Confirm,
        DepotPicks.Count(p => p.IsSelected),
        Services.Downloads.ByteFormat.Size(DepotPicks.Where(p => p.IsSelected).Sum(p => p.Size)));

    public bool HasDepotSelection => DepotPicks.Any(p => p.IsSelected);

    [ObservableProperty] private string _depotOutDir = "";

    [ObservableProperty] private long? _freeBytes;

    partial void OnDepotOutDirChanged(string value)
    {
        FreeBytes = DepotDownloaderService.FreeSpaceFor(value);
        RaiseSpaceProps();
    }

    public long RequiredBytes =>
        DepotPicks.Where(p => p is { IsSelected: true, CanDownload: true }).Sum(p => p.Size);

    public bool HasEnoughSpace => FreeBytes is not { } free || free >= RequiredBytes;

    public string SpaceLabel => FreeBytes is not { } free
        ? ""
        : string.Format(Resources.Strings.Builds_Select_Space,
            Services.Downloads.ByteFormat.Size(RequiredBytes),
            Services.Downloads.ByteFormat.Size(free),
            DepotDownloaderService.DriveOf(DepotOutDir));

    private void RaiseSpaceProps()
    {
        OnPropertyChanged(nameof(RequiredBytes));
        OnPropertyChanged(nameof(HasEnoughSpace));
        OnPropertyChanged(nameof(SpaceLabel));
    }

    [RelayCommand]
    private async Task ChangeDepotFolderAsync()
    {
        var picks = DepotPicks;
        string? folder = await LuaToolsGui.Platform.FolderPicker.PickFolderAsync(
            initialDirectory: DepotOutDir, title: Resources.Strings.Builds_Select_ChooseFolder);
        if (folder is not null && IsSelectMode && ReferenceEquals(picks, DepotPicks)) DepotOutDir = folder;
    }

    private void OnPickChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DepotPickRow.IsSelected)) return;
        OnPropertyChanged(nameof(DownloadConfirmLabel));
        OnPropertyChanged(nameof(HasDepotSelection));
        RaiseSpaceProps();
    }

    /// <summary>
    /// One entry point for both the desktop Depots button and the Steam Store
    /// overlay. Always load the selected app before showing the same raw-depot
    /// picker; never silently queue a download or invoke Steam's install API.
    /// </summary>
    public async Task<bool> OpenDepotPickerForAppAsync(long appId)
    {
        if (appId is <= 0 or > uint.MaxValue) return false;
        await SelectAppAsync(appId);
        if (ActiveGame?.AppId != appId) return false;
        if (!CanStartDepotDownload)
            await LoadDepotsAsync();
        if (!CanStartDepotDownload) return false;
        if (!IsSelectMode) StartDepotDownload();
        return IsSelectMode && ActiveGame?.AppId == appId;
    }

    [RelayCommand]
    private void StartDepotDownload()
    {
        if (!CanStartDepotDownload || IsSelectMode || ActiveGame is not { } game) return;

        foreach (var old in DepotPicks) old.PropertyChanged -= OnPickChanged;

        string? steamLanguage = SteamService.SteamLanguage;

        var keys = _depotTool.ResolveKeys(game.AppId, _loadedDepotLua);

        var picks = _allInLua
            .Where(r => !r.IsDlc || r.Size > 0)
            .Select(r =>
            {
                string? mid = r.DownloadManifestId;
                string? path = mid is null ? null : _depotTool.ResolveManifestPath(r.Id, mid);

                long size =
                    ManifestFile.TryRead(path) is { SizeOnDisk: > 0 } mf ? mf.SizeOnDisk
                    : r.ManifestId is not null && r.LuaSize > 0 ? r.LuaSize
                    : r.Size > 0 ? r.Size
                    : r.LuaSize;

                string? blocked =
                    mid is null && r.FromAppId is null ? Resources.Strings.Builds_Select_NoManifest
                    : !keys.ContainsKey(r.Id) ? Resources.Strings.Builds_Select_NoKey
                    : path is null && !_depotTool.CanFetchManifests ? Resources.Strings.Builds_Select_SignIn
                    : null;

                var pick = new DepotPickRow
                {
                    DepotId = r.Id,
                    Title = r.Title,
                    Meta = r.Meta,
                    Size = size,
                    ManifestId = mid,
                    ManifestPath = path,
                    Os = r.Os,
                    Language = r.Language,
                    IsDlc = r.IsDlc,
                    FromAppId = r.FromAppId,
                    BlockReason = blocked,
                };
                pick.IsSelected = pick.CanDownload && !pick.IsOtherPlatform && !pick.IsShared
                                  && WantedLanguage(pick.Language, steamLanguage);
                return pick;
            })
            .ToList();

        ApplyNoLanguageMatchFallback(picks);

        foreach (var p in picks) p.PropertyChanged += OnPickChanged;
        DepotPicks = picks;

        string defaultRoot = DefaultDepotFolder(DownloadsFolder(), game.AppId, SelectedVariant?.BuildId);
        try { Directory.CreateDirectory(defaultRoot); } catch { /* the Change picker still opens */ }
        DepotOutDir = defaultRoot;

        _depotPickerTarget = CurrentDepotTarget;
        _depotPickerKeys = keys;
        IsSelectMode = true;
        OnPropertyChanged(nameof(DownloadConfirmLabel));
        OnPropertyChanged(nameof(HasDepotSelection));
        RaiseSpaceProps();
    }

    [RelayCommand]
    private void CancelDepotDownload()
    {
        foreach (var p in DepotPicks) p.PropertyChanged -= OnPickChanged;
        DepotPicks = [];
        _depotPickerTarget = null;
        _depotPickerKeys = null;
        IsSelectMode = false;
        OnPropertyChanged(nameof(DownloadConfirmLabel));
        OnPropertyChanged(nameof(HasDepotSelection));
        RaiseSpaceProps();
    }

    private static bool WantedLanguage(string? depotLanguage, string? steamLanguage) =>
        depotLanguage is null
        || depotLanguage.Equals("english", StringComparison.OrdinalIgnoreCase)
        || (steamLanguage is not null
            && depotLanguage.Equals(steamLanguage, StringComparison.OrdinalIgnoreCase));

    private static void ApplyNoLanguageMatchFallback(IReadOnlyList<DepotPickRow> picks)
    {
        if (picks.Any(p => p.IsSelected && !p.IsDlc)) return; // neutral content (or a match) covers it

        var languageDepots = picks.Where(p => p.Language is not null).ToList();
        if (languageDepots.Count == 0) return;      // nothing language-specific to fall back to

        foreach (var p in languageDepots)
            p.IsSelected = p.CanDownload && !p.IsOtherPlatform && !p.IsShared;
    }

    [RelayCommand]
    private void SelectAllDepots()
    {
        foreach (var p in DepotPicks) p.IsSelected = p.CanDownload;
    }

    internal static string DefaultDepotFolder(string downloads, long appId, string? buildId)
    {
        string appFolder = Path.Combine(downloads, "LuaTools Depots",
            appId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return buildId is { Length: > 0 and <= 20 } && buildId.All(char.IsAsciiDigit)
            ? Path.Combine(appFolder, "build-" + buildId)
            : appFolder;
    }

    private static string DownloadsFolder()
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("xdg-user-dir")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add("DOWNLOAD");
            using var proc = System.Diagnostics.Process.Start(psi);
            if (proc is not null)
            {
                string? dir = proc.StandardOutput.ReadToEnd().Trim();
                proc.WaitForExit(3000);
                if (dir.Length > 0 && Directory.Exists(dir)) return dir;
            }
        }
        catch { /* no xdg-user-dir: fall through to the profile-relative guess */ }

        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string guess = Path.Combine(profile, "Downloads");
        return Directory.Exists(guess) ? guess : profile;
    }

    [RelayCommand]
    private void ConfirmDepotDownload()
    {
        if (!IsSelectMode) return;
        if (ActiveGame is not { } game || _depotPickerTarget != CurrentDepotTarget)
        {
            CancelDepotDownload();
            return;
        }

        var selections = DepotPicks
            .Where(p => p is { IsSelected: true, CanDownload: true })
            .Select(p => new DepotSelection(p.DepotId, p.ManifestId, p.ManifestPath, p.Size)
            {
                FromAppId = p.FromAppId,
            })
            .ToList();
        if (selections.Count == 0) return;

        string outDir = DepotOutDir;

        string name = string.IsNullOrWhiteSpace(game.Name) ? game.AppId.ToString() : game.Name;
        var selectedIds = selections.Select(depot => depot.DepotId).ToHashSet();
        var selectedKeys = _depotPickerKeys?.Where(entry => selectedIds.Contains(entry.Key))
            .ToDictionary() ?? [];
        var job = _jobs.CreateDepotJob(game.AppId, name, selections, outDir, selectedKeys: selectedKeys);
        if (!ReferenceEquals(_queue.Enqueue(job).Job, job))
        {
            _toast.Show(Resources.Strings.Builds_Title,
                "This game already has a depot download. Finish or cancel it in Downloads before starting another.");
            return;
        }
        CancelDepotDownload();
        RequestShowDownloads?.Invoke();
    }

    public Action? RequestShowDownloads { get; set; }


    [ObservableProperty] private bool _isLoadingDepots;
    [ObservableProperty] private string? _depotError;

    [ObservableProperty] private bool _editingInactiveBuild;

    private IReadOnlyList<DepotRow> _allInLua = [];
    private IReadOnlyList<DepotRow> _allMissing = [];
    private IReadOnlyList<DepotRow> _allUnknown = [];

    [ObservableProperty] private IReadOnlyList<DepotRow> _inLua = [];
    [ObservableProperty] private IReadOnlyList<DepotRow> _missing = [];
    [ObservableProperty] private IReadOnlyList<DepotRow> _unknown = [];

    [ObservableProperty] private string _depotSearchText = "";

    partial void OnDepotSearchTextChanged(string value)
    {
        ApplyDepotFilter();
        OnPropertyChanged(nameof(HasNoDepotMatches));
    }

    public bool HasNoDepotMatches =>
        !string.IsNullOrWhiteSpace(DepotSearchText) && !IsLoadingDepots
        && InLua.Count == 0 && Missing.Count == 0 && Unknown.Count == 0;

    private void ApplyDepotFilter()
    {
        string q = DepotSearchText;
        InLua = _allInLua.Where(r => r.Matches(q)).ToList();
        Missing = _allMissing.Where(r => r.Matches(q)).ToList();
        Unknown = _allUnknown.Where(r => r.Matches(q)).ToList();
        OnPropertyChanged(nameof(HasNoDepotMatches));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InLuaToggleLabel))]
    private bool _isInLuaExpanded = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MissingToggleLabel))]
    private bool _isMissingExpanded = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnknownToggleLabel))]
    private bool _isUnknownExpanded;

    public int InLuaCount => InLua.Count;
    public int MissingCount => Missing.Count;
    public int UnknownCount => Unknown.Count;
    public bool HasInLua => InLua.Count > 0;
    public bool HasMissing => Missing.Count > 0;
    public bool HasUnknown => Unknown.Count > 0;
    public string InLuaToggleLabel => $"{(IsInLuaExpanded ? "▾" : "▸")} {Resources.Strings.Manage_Toggle_InLua}";
    public string MissingToggleLabel => $"{(IsMissingExpanded ? "▾" : "▸")} {Resources.Strings.Manage_Toggle_Missing}";
    public string UnknownToggleLabel => $"{(IsUnknownExpanded ? "▾" : "▸")} {Resources.Strings.Manage_Toggle_Unknown}";

    partial void OnInLuaChanged(IReadOnlyList<DepotRow> value)
    { OnPropertyChanged(nameof(InLuaCount)); OnPropertyChanged(nameof(HasInLua)); }
    partial void OnMissingChanged(IReadOnlyList<DepotRow> value)
    { OnPropertyChanged(nameof(MissingCount)); OnPropertyChanged(nameof(HasMissing)); }
    partial void OnUnknownChanged(IReadOnlyList<DepotRow> value)
    { OnPropertyChanged(nameof(UnknownCount)); OnPropertyChanged(nameof(HasUnknown)); }

    [RelayCommand] private void ToggleInLua() => IsInLuaExpanded = !IsInLuaExpanded;
    [RelayCommand] private void ToggleMissing() => IsMissingExpanded = !IsMissingExpanded;
    [RelayCommand] private void ToggleUnknown() => IsUnknownExpanded = !IsUnknownExpanded;

    [RelayCommand]
    private static void OpenSteamDb(DepotRow row) => SteamService.OpenUrl(row.SteamDbUrl);

    [RelayCommand]
    private void CopyAppId()
    {
        if (ActiveGame is not { } game) return;
        if (!SteamService.CopyToClipboard(game.AppId.ToString()))
            _toast.Show(Resources.Strings.Common_CopyAppId, Resources.Strings.Err_ClipboardBusy, error: true);
    }

    [RelayCommand]
    private void ToggleLock(DepotRow row)
    {
        if (row.CanLock) EditLive(row, text => LuaEditor.SetDepotLocked(text, row.ToggleId, !row.IsLocked));
    }

    [RelayCommand]
    private void ToggleEnabled(DepotRow row)
    {
        if (row.CanEnable) EditLive(row, text => LuaEditor.SetDepotEnabled(text, row.ToggleId, !row.IsEnabled));
    }

    private void EditLive(DepotRow row, Func<string, string> edit)
    {
        if (ActiveGame is not { } game) return;

        using var gate = TryBeginAppWrite(game.AppId);
        if (gate is null) return;
        bool editingLive = SelectionDescribesLive;
        var target = SelectedVariant?.Variant;

        string before = editingLive || target is null
            ? _vault.ReadLiveText(game.AppId)
            : _vault.ReadText(game.AppId, target.Hash);
        if (string.IsNullOrEmpty(before)) return;

        string after = edit(before);
        if (after == before) return; // already in that state. Don't churn the file or the UI

        bool ok;
        string? newHash = null;
        _suppressDepotReload = true;
        try
        {
            if (editingLive || target is null)
            {
                RememberEditBase(game.AppId);
                ok = _vault.WriteLive(game.AppId, after);
            }
            else
            {
                var updated = _vault.UpdateVariant(game.AppId, target.Hash, after);
                ok = updated is not null;
                newHash = updated?.Hash; // content-addressed: editing renames the stored file
            }
            if (ok) RefreshVariants(appLocked: true);
        }
        finally { _suppressDepotReload = false; }

        if (!ok)
        {
            _toast.Show(Resources.Strings.Builds_Title, Resources.Strings.Builds_Save_Failed, error: true);
            return;
        }

        if (newHash is not null)
            SelectedVariant = Variants.FirstOrDefault(v => v.Hash == newHash) ?? SelectedVariant;

        _ = LoadDepotsAsync(quiet: true);
    }

    private void RememberEditBase(long appId)
    {
        if (_vault.GetActiveVariant(appId) is { Kind: not LuaVariantKind.Default } current)
            _vault.SetEditBase(appId, current.Hash);
    }

    private async Task LoadDepotsAsync(bool quiet = false)
    {
        long token = ++_depotLoadToken;
        if (IsSelectMode && _depotPickerTarget != CurrentDepotTarget) CancelDepotDownload();
        OnPropertyChanged(nameof(CanStartDepotDownload));
        if (ActiveGame is not { } game)
        {
            _allInLua = []; _allMissing = []; _allUnknown = [];
            InLua = []; Missing = []; Unknown = []; DepotError = null; IsLoadingDepots = false;
            return;
        }

        DepotError = null;
        if (!quiet)
        {
            IsLoadingDepots = true;
            _allInLua = []; _allMissing = []; _allUnknown = [];
            InLua = []; Missing = []; Unknown = [];
            LatestBuildLabel = null;
        }

        long appId = game.AppId;

        bool editingLive = SelectionDescribesLive;
        EditingInactiveBuild = !editingLive;

        string? storedHash = editingLive ? null : SelectedVariant!.Hash;

        var lua = await Task.Run(() => storedHash is not null
            ? ParseVariant(appId, storedHash)
            : _vault.LivePath(appId) is { } live ? LuaFileParser.Parse(live, appId) : null);

        if (token != _depotLoadToken) return; // user moved on

        var info = await _depotInfo.GetAsync(game.AppId);
        if (token != _depotLoadToken) return;

        if (info is null)
        {
            DepotError = Resources.Strings.Manage_DepotError;
            IsLoadingDepots = false;
            return;
        }

        if (info.PublicBuildId is not null)
            LatestBuildLabel = string.Format(Resources.Strings.Builds_LatestBuild, info.PublicBuildId);

        BuildRows(info, lua);
        _loadedDepotLua = lua;
        _resolvedDepotLoadToken = token;
        IsLoadingDepots = false;
        OnPropertyChanged(nameof(CanStartDepotDownload));

        var named = Declarations(lua).Where(e => e.Value.Comment is not null).Select(e => e.Key).ToHashSet();
        var unnamedDlc = info.Depots.Where(d => d.DlcAppId is not null).Select(d => d.DlcAppId!.Value)
            .Concat(info.DlcIds).Distinct()
            .Where(a => _appList.GetName(a) is null && _appInfo.GetCached(a)?.Name is null && !named.Contains(a))
            .ToList();

        if (unnamedDlc.Count > 0)
        {
            await Parallel.ForEachAsync(unnamedDlc, new ParallelOptions { MaxDegreeOfParallelism = 4 },
                async (id, _) => await _appInfo.ResolveAsync(id));
            if (token == _depotLoadToken) BuildRows(info, lua); // caches now populated
        }
    }

    private static void AddDeclaredButUnlisted(
        List<ContentDepot> items, Dictionary<long, LuaEntry> declared, long baseAppId,
        HashSet<long> depotDlcIds)
    {
        var known = items.Select(d => d.Id).ToHashSet();

        foreach (var (id, entry) in declared)
        {
            if (known.Contains(id) || depotDlcIds.Contains(id)) continue;

            if (id == baseAppId) continue;

            bool isDepot = entry.HasKey;

            long? fromAppId = isDepot ? SharedOwnerFromComment(entry.Comment) : null;

            items.Add(new ContentDepot(id, entry.SizeOnDisk ?? 0, isDepot ? null : id,
                fromAppId is not null,
                Os: null, Language: isDepot ? LanguageFromComment(entry.Comment) : null)
            { FromAppId = fromAppId });
        }
    }

    private static readonly HashSet<string> SteamLanguageCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "arabic", "bulgarian", "schinese", "tchinese", "czech", "danish", "dutch", "english", "finnish",
        "french", "german", "greek", "hungarian", "indonesian", "italian", "japanese", "koreana",
        "norwegian", "polish", "portuguese", "brazilian", "romanian", "russian", "spanish", "latam",
        "swedish", "thai", "turkish", "ukrainian", "vietnamese",
    };

    private static string? LanguageFromComment(string? comment)
    {
        if (string.IsNullOrWhiteSpace(comment)) return null;
        foreach (string word in comment.Split(new[] { ' ', '	', '(', ')', ',', '-', ':' },
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (SteamLanguageCodes.TryGetValue(word, out string? code)) return code.ToLowerInvariant();
        return null;
    }

    private static long? SharedOwnerFromComment(string? comment) =>
        comment is not null && SharedFromAppRegex().Match(comment) is { Success: true } m
        && long.TryParse(m.Groups[1].Value, out long owner)
            ? owner
            : null;

    [GeneratedRegex(@"Shared\s+from\s+App\s+(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex SharedFromAppRegex();

    private static Dictionary<long, LuaEntry> Declarations(LuaContents? lua)
    {
        var all = new Dictionary<long, LuaEntry>();
        if (lua is null) return all;
        foreach (var e in lua.DisabledEntries) all[e.Id] = e;
        foreach (var e in lua.Entries) all[e.Id] = e;   // an active line wins over a commented one
        return all;
    }

    private LuaContents? ParseVariant(long appId, string? hash)
    {
        if (hash is null) return null;
        string tmp = Path.Combine(Path.GetTempPath(), $"luabuilds_{Guid.NewGuid():N}.lua");
        try
        {
            File.WriteAllText(tmp, _vault.ReadText(appId, hash));
            return LuaFileParser.Parse(tmp, appId);
        }
        catch { return null; }
        finally { try { File.Delete(tmp); } catch { /* best effort */ } }
    }

    private void BuildRows(AppDepotInfo info, LuaContents? lua)
    {
        var declared = Declarations(lua);
        var active = lua?.Entries.Select(e => e.Id).ToHashSet() ?? [];
        long baseAppId = lua?.BaseAppId ?? info.AppId;
        var luaNames = declared.Where(kv => kv.Value.Comment is not null)
            .ToDictionary(kv => kv.Key, kv => kv.Value.Comment!);

        var items = new List<ContentDepot>(info.Depots);
        var depotDlcIds = info.Depots.Where(d => d.DlcAppId is not null).Select(d => d.DlcAppId!.Value).ToHashSet();
        foreach (long dlcId in info.DlcIds)
            if (!depotDlcIds.Contains(dlcId))
                items.Add(new ContentDepot(dlcId, 0, dlcId, IsShared: false, Os: null, Language: null));

        AddDeclaredButUnlisted(items, declared, baseAppId, depotDlcIds);

        bool DlcNameKnown(long dlcId) =>
            _appList.GetName(dlcId) is not null || _appInfo.GetCached(dlcId)?.Name is not null || luaNames.ContainsKey(dlcId);

        DepotRow Row(ContentDepot d)
        {
            string? steamName = d.DlcAppId is { } dlcId ? (_appList.GetName(dlcId) ?? _appInfo.GetCached(dlcId)?.Name) : null;
            string title =
                steamName
                ?? luaNames.GetValueOrDefault(d.Id)
                ?? (d.IsDlc ? string.Format(Resources.Strings.Manage_DlcName, d.DlcAppId)
                    : d.IsShared ? Resources.Strings.Manage_SharedDepot : Resources.Strings.Manage_Depot);

            var meta = new List<string> { d.Id.ToString() };
            if (d.Size > 0) meta.Add(FormatSize(d.Size));
            if (!string.IsNullOrWhiteSpace(d.Os)) meta.Add(PrettyOs(d.Os));
            if (!string.IsNullOrWhiteSpace(d.Language)) meta.Add(d.Language!);

            string url = d.DlcAppId is { } dlc
                ? $"https://steamdb.info/app/{dlc}/"
                : $"https://steamdb.info/depot/{d.Id}/";

            long declId = declared.ContainsKey(d.Id) ? d.Id : d.DlcAppId ?? d.Id;
            declared.TryGetValue(declId, out var entry);
            bool inLua = entry is not null;

            return new DepotRow(d.Id, title, string.Join("  ·  ", meta), d.IsDlc, d.IsShared, url,
                entry?.ManifestId, entry?.CommentedManifestId, d.PublicManifestId,
                IsInLua: inLua,
                IsEnabled: active.Contains(declId),
                CanToggle: inLua,   // anything the lua declares can be switched, in any variant
                IsBaseApp: declId == baseAppId)
            {
                ToggleId = declId, Size = d.Size, Os = d.Os, Language = d.Language,
                FromAppId = d.FromAppId, LuaSize = entry?.SizeOnDisk ?? 0,
            };
        }

        bool IsInLua(ContentDepot d) => declared.ContainsKey(d.Id) || (d.DlcAppId is { } a && declared.ContainsKey(a));

        bool IsUnknown(ContentDepot d) =>
            d.IsShared
            || (d.IsDlc && !DlcNameKnown(d.DlcAppId!.Value))
            || (!d.IsDlc && d.Size == 0);

        _allInLua = items.Where(IsInLua).Select(Row).ToList();
        _allMissing = items.Where(d => !IsInLua(d) && !IsUnknown(d)).Select(Row).ToList();
        _allUnknown = items.Where(d => !IsInLua(d) && IsUnknown(d)).Select(Row).ToList();
        ApplyDepotFilter();
    }

    private static string PrettyOs(string os) => os switch
    {
        "windows" => "Windows",
        "macos" or "macosx" => "macOS",
        "linux" => "Linux",
        _ => os
    };

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "";
        double gb = bytes / 1024d / 1024d / 1024d;
        if (gb >= 1) return $"{gb:0.##} GB";
        double mb = bytes / 1024d / 1024d;
        return $"{mb:0.#} MB";
    }

    private static void OnUi(Action action) => LuaToolsGui.Platform.UiThread.Invoke(action);
}
