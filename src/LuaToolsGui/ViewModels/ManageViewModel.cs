using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Services;

namespace LuaToolsGui.ViewModels;

public partial class LuaTileViewModel : ObservableObject
{
    public long AppId { get; }
    public string FilePath { get; }
    public DateTime AddedAt { get; }
    public string AddedLabel =>
        "Added " + AddedAt.ToString(@"MMM d, \'yy", System.Globalization.CultureInfo.InvariantCulture);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AddedReleaseLabel))]
    private string _releaseLabel = "";

    public string AddedReleaseLabel =>
        string.IsNullOrEmpty(ReleaseLabel) ? AddedLabel : $"{AddedLabel}  •  {ReleaseLabel}";

    private int _resolving; // 0/1 in-progress guard; retries on later views while Cover is still null
    private bool _nameIsPlaceholder; // cleared once a real name is resolved, so we stop re-fetching

    [ObservableProperty] private string _name;
    [ObservableProperty] private Avalonia.Media.IImage? _cover;
    [ObservableProperty] private bool _isSelected;

    [ObservableProperty] private bool _detailsLoaded;

    [ObservableProperty] private string? _variantBadge;

    public void UpdateReleaseLabel(SteamAppInfoCache appInfo)
    {
        var data = appInfo.GetFilterData(AppId);
        string? text = data?.ReleaseDateText;
        if (string.IsNullOrWhiteSpace(text)) { ReleaseLabel = ""; return; }

        text = System.Text.RegularExpressions.Regex.Replace(text, @"\b(19|20)(\d{2})\b", "'$2");
        ReleaseLabel = $"Released {text}";
    }

    public Action? SelectionChanged { get; set; }
    partial void OnIsSelectedChanged(bool value) => SelectionChanged?.Invoke();

    public LuaTileViewModel(long appId, string filePath, DateTime addedAt, string name, bool nameIsPlaceholder)
    {
        AppId = appId;
        FilePath = filePath;
        AddedAt = addedAt;
        _name = name;
        _nameIsPlaceholder = nameIsPlaceholder;
    }

    public async Task EnsureResolvedAsync(SteamAppInfoCache appInfo, CoverCache covers)
    {
        if (string.IsNullOrEmpty(ReleaseLabel)) OnUi(() => UpdateReleaseLabel(appInfo));

        if (Cover is not null) return;
        if (Interlocked.Exchange(ref _resolving, 1) == 1) return;
        try
        {
            string? local = await ResolveCoverFileAsync(AppId, appInfo, covers,
                name => { if (_nameIsPlaceholder) SetName(name); });

            if (_nameIsPlaceholder)
            {
                var info = appInfo.GetCached(AppId) ?? await appInfo.ResolveAsync(AppId);
                if (!string.IsNullOrWhiteSpace(info?.Name)) SetName(info!.Name);
            }

            if (local is null) return;
            var image = await Task.Run(() => LoadFrozen(local));
            if (image is not null) OnUi(() => Cover = image);
        }
        finally
        {
            Interlocked.Exchange(ref _resolving, 0);
        }
    }

    public static async Task<string?> ResolveCoverFileAsync(
        long appId, SteamAppInfoCache appInfo, CoverCache covers, Action<string>? onName = null)
    {
        string? local = covers.GetLocalPath(appId);
        if (local is not null) return local;
        if (covers.IsKnownMissing(appId)) return null;

        local = await covers.EnsureAsync(appId, SteamAppInfoCache.GuessHeaderImageUrl(appId));
        if (local is not null) return local;

        var info = appInfo.GetCached(appId) ?? await appInfo.ResolveAsync(appId);
        if (onName is not null && !string.IsNullOrWhiteSpace(info?.Name)) onName(info!.Name);
        if (!string.IsNullOrWhiteSpace(info?.HeaderImage))
            local = await covers.EnsureAsync(appId, info!.HeaderImage!);

        if (local is null && info is not null) covers.MarkMissing(appId);
        return local;
    }

    private static Avalonia.Media.IImage? LoadFrozen(string path)
    {
        try
        {
            var bmp = new Avalonia.Media.Imaging.Bitmap(path);
            return bmp;
        }
        catch
        {
            return null; // unreadable file → leave blank
        }
    }

    private void SetName(string name)
    {
        _nameIsPlaceholder = false; // got a real name. Don't re-resolve
        OnUi(() => Name = name);
    }

    private static void OnUi(Action action) => LuaToolsGui.Platform.UiThread.Invoke(action);

    public bool Matches(string q) =>
        Name.Contains(q, StringComparison.OrdinalIgnoreCase) || AppId.ToString().Contains(q);
}

public partial class ManageViewModel : PagedListViewModel<LuaTileViewModel>
{
    private readonly SteamService _steam;
    private readonly SteamAppListCache _appList;
    private readonly SteamAppInfoCache _appInfo;
    private readonly CoverCache _covers;
    private readonly ToastService _toast;
    private readonly SettingsService _settings;
    private readonly SteamlessService _steamless;

    private List<LuaTileViewModel> _all = [];
    private CancellationTokenSource? _prefetchCts;

    public Action<long>? NavigateToAdd { get; set; }

    public Action<long>? NavigateToBuilds { get; set; }


    [ObservableProperty] private string _searchText = "";

    [ObservableProperty] private bool _isFilterPanelOpen;

    public const string AnyOption = "Any";

    public ObservableCollection<string> TypeOptions { get; } = [AnyOption];
    public ObservableCollection<string> GenreOptions { get; } = [AnyOption];
    public ObservableCollection<string> YearOptions { get; } = [AnyOption];
    public ObservableCollection<string> PriceOptions { get; } = [AnyOption, "Free", "Paid"];
    public ObservableCollection<string> ContentOptions { get; } = [AnyOption, "Hide adult", "Adult only"];
    public ObservableCollection<string> SortOptions { get; } =
        ["Recently added", "Name (A–Z)", "Release date (newest)", "Metacritic", "Most reviewed"];

    [ObservableProperty][NotifyPropertyChangedFor(nameof(HasActiveFilters))] private string _selectedType = AnyOption;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HasActiveFilters))] private string _selectedGenre = AnyOption;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HasActiveFilters))] private string _selectedYear = AnyOption;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HasActiveFilters))] private string _selectedPrice = AnyOption;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(HasActiveFilters))] private string _selectedContent = AnyOption;
    [ObservableProperty] private string _selectedSort = "Recently added";

    protected override void SavePageSizeSetting(int size) => _settings.ManagePageSize = size;

    public bool HasActiveFilters =>
        SelectedType != AnyOption || SelectedGenre != AnyOption || SelectedYear != AnyOption ||
        SelectedPrice != AnyOption || SelectedContent != AnyOption;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilterPendingText))]
    private int _pendingDetailsCount;

    [ObservableProperty] private bool _hasPendingDetails;

    partial void OnPendingDetailsCountChanged(int value) => HasPendingDetails = value > 0;

    public string FilterPendingText =>
        string.Format(Resources.Strings.Manage_FetchingDetails, PendingDetailsCount);

    partial void OnSelectedTypeChanged(string value) => ApplyFilter();
    partial void OnSelectedGenreChanged(string value) => ApplyFilter();
    partial void OnSelectedYearChanged(string value) => ApplyFilter();
    partial void OnSelectedPriceChanged(string value) => ApplyFilter();
    partial void OnSelectedContentChanged(string value) => ApplyFilter();
    partial void OnSelectedSortChanged(string value) => ApplyFilter();


    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailOpen))]
    private LuaTileViewModel? _selectedTile;

    public bool IsDetailOpen => SelectedTile is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSelecting))]
    [NotifyPropertyChangedFor(nameof(SelectionLabel))]
    private int _selectedCount;

    public bool IsSelecting => SelectedCount > 0;
    public string SelectionLabel => string.Format(Resources.Strings.Manage_SelectionLabel, SelectedCount);

    public ManageViewModel(SteamService steam, SteamAppListCache appList, SteamAppInfoCache appInfo,
        CoverCache covers, ToastService toast, SettingsService settings,
        SteamlessService steamless)
    {
        _steam = steam;
        _appList = appList;
        _appInfo = appInfo;
        _covers = covers;
        _toast = toast;
        _settings = settings;
        _steamless = steamless;
        InitPageSize(settings.ManagePageSize);
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    public void ResolveTile(LuaTileViewModel tile) => _ = tile.EnsureResolvedAsync(_appInfo, _covers);

    protected override void OnPageSliced(IReadOnlyList<LuaTileViewModel> slice)
    {
        foreach (var tile in slice) ResolveTile(tile);
    }

    public async Task OpenDetailForAppIdAsync(long appId)
    {
        var tile = _all.FirstOrDefault(t => t.AppId == appId);
        if (tile is null)
        {
            await LoadAsync();
            tile = _all.FirstOrDefault(t => t.AppId == appId);
        }

        if (tile is not null) await OpenDetailAsync(tile);
        else _toast.Show(Resources.Strings.Manage_Toast_NotFound_Title, Resources.Strings.Manage_Toast_NotFound_Body, error: true);
    }


    [ObservableProperty] private AppOverview? _overview;

    [RelayCommand]
    private async Task OpenDetailAsync(LuaTileViewModel tile)
    {
        SelectedTile = tile;
        Overview = _appInfo.GetOverview(tile.AppId); // instant when the blob is already on disk

        await tile.EnsureResolvedAsync(_appInfo, _covers);

        if (Overview is null && await _appInfo.EnsureFullDetailsAsync(tile.AppId) && SelectedTile == tile)
            Overview = _appInfo.GetOverview(tile.AppId);
    }

    [RelayCommand]
    private void CloseDetail()
    {
        SelectedTile = null;
        Overview = null;
    }

    [RelayCommand]
    private void ManageBuild(LuaTileViewModel tile) => NavigateToBuilds?.Invoke(tile.AppId);

    public Action<long, string>? OpenLaunchOptions { get; set; }

    [RelayCommand]
    private void EditLaunchOptions(LuaTileViewModel tile) => OpenLaunchOptions?.Invoke(tile.AppId, tile.Name);

    public Action<long, string>? OpenGameTools { get; set; }

    [RelayCommand]
    private void EditGameTools(LuaTileViewModel tile) => OpenGameTools?.Invoke(tile.AppId, tile.Name);

    [RelayCommand]
    private static void OpenStorePage(LuaTileViewModel tile) =>
        SteamService.OpenUrl($"steam://store/{tile.AppId}");

    [RelayCommand]
    private static void OpenInSteam(LuaTileViewModel tile) =>
        SteamService.OpenUrl($"steam://nav/games/details/{tile.AppId}");

    [RelayCommand]
    private async Task RevealFile(LuaTileViewModel tile)
    {
        string path = tile.FilePath;
        if (!await Task.Run(() => SteamService.RevealInExplorer(path)))
            _toast.Show(Resources.Strings.Common_ShowInFolder,
                string.Format(Resources.Strings.Err_PathMissing, path), error: true);
    }

    [RelayCommand]
    private void CopyAppId(LuaTileViewModel tile)
    {
        if (!SteamService.CopyToClipboard(tile.AppId.ToString()))
            _toast.Show(Resources.Strings.Common_CopyAppId, Resources.Strings.Err_ClipboardBusy, error: true);
    }

    [RelayCommand]
    private void Update(LuaTileViewModel tile) => NavigateToAdd?.Invoke(tile.AppId);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotBusy))]
    private bool _isBusy;
    public bool NotBusy => !IsBusy;

    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _isProgressIndeterminate;

    [RelayCommand]
    private async Task RemoveDrm(LuaTileViewModel? tile)
    {
        if (tile is null || IsBusy) return;

        var confirm = await LuaToolsGui.Platform.MsgBox.ConfirmAsync(
            Resources.Strings.Manage_Steamless_Confirm_Body,
            Resources.Strings.Manage_Steamless_Confirm_Title);
        if (!confirm) return;

        IsBusy = true;
        IsProgressIndeterminate = true;
        Progress = 0;
        var prog = new Progress<double?>(p =>
        {
            IsProgressIndeterminate = p is null;
            if (p is not null) Progress = p.Value * 100;
        });

        try
        {
            var result = await _steamless.PatchGameAsync(tile.AppId, prog);
            if (result.Failed)
            {
                string msg = result.Error switch
                {
                    "no-install" => Resources.Strings.Manage_Steamless_NoInstall,
                    "no-exe" => Resources.Strings.Manage_Steamless_NoInstall,
                    _ => string.Format(Resources.Strings.Manage_Steamless_Failed, ""),
                };
                _toast.Show(Resources.Strings.Manage_Action_RemoveDrm, msg, error: true);
            }
            else
            {
                _toast.Show(Resources.Strings.Manage_Action_RemoveDrm,
                    string.Format(Resources.Strings.Manage_Toast_Steamless_Done, result.Patched, result.Unchanged));
            }
        }
        catch (Exception ex)
        {
            _toast.Show(Resources.Strings.Manage_Action_RemoveDrm,
                string.Format(Resources.Strings.Manage_Steamless_Failed, ex.Message), error: true);
        }
        finally
        {
            IsBusy = false;
            IsProgressIndeterminate = false;
        }
    }

    [RelayCommand]
    private async Task Delete(LuaTileViewModel tile)
    {
        var result = await LuaToolsGui.Platform.MsgBox.ConfirmAsync(
            string.Format(Resources.Strings.Manage_Delete_Body, tile.Name, tile.AppId),
            Resources.Strings.Manage_Delete_Title);
        if (!result) return;

        if (!TryDeleteFile(tile.FilePath, tile.Name)) return;
        RemoveTile(tile);
    }

    private void RecountSelection() => SelectedCount = _all.Count(t => t.IsSelected);

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var t in _all.Where(t => t.IsSelected)) t.IsSelected = false;
        SelectedCount = 0;
    }

    [RelayCommand]
    private async Task DeleteSelected()
    {
        var targets = _all.Where(t => t.IsSelected).ToList();
        if (targets.Count == 0) return;

        var result = await LuaToolsGui.Platform.MsgBox.ConfirmAsync(
            string.Format(Resources.Strings.Manage_DeleteMany_Body, targets.Count),
            Resources.Strings.Manage_DeleteMany_Title);
        if (!result) return;

        int failed = 0;
        foreach (var t in targets)
        {
            if (TryDeleteFile(t.FilePath, t.Name, silent: true))
            {
                t.SelectionChanged = null;
                _all.Remove(t);
                if (SelectedTile == t) CloseDetail();
            }
            else failed++;
        }
        ApplyFilter();
        SelectedCount = _all.Count(t => t.IsSelected);

        if (failed > 0)
            LuaToolsGui.Platform.MsgBox.ShowError(
                string.Format(Resources.Strings.Manage_RemoveFailed_Count, failed),
                Resources.Strings.Manage_RemoveFailed_Title);

    }

    private bool TryDeleteFile(string path, string name, bool silent = false)
    {
        try
        {
            if (!long.TryParse(Path.GetFileNameWithoutExtension(path), out long appId) ||
                appId is <= 0 or > uint.MaxValue)
                throw new InvalidDataException("Invalid Lua App ID.");
            using var gate = SharedDownloadLock.TryAcquireApp(appId)
                ?? throw new IOException("LuaTools could not lock this game. Wait for the current operation and try again.");
            LuaToolsCleanup.Remove(appId, _steam, new LuaVault(_steam), new CacheService());
            return true;
        }
        catch (Exception ex)
        {
            if (!silent)
                LuaToolsGui.Platform.MsgBox.ShowError(
                    string.Format(Resources.Strings.Manage_RemoveFailed_Named, name, ex.Message),
                    Resources.Strings.Manage_RemoveFailed_Title);
            return false;
        }
    }

    private void RemoveTile(LuaTileViewModel tile)
    {
        tile.SelectionChanged = null;
        _all.Remove(tile);
        if (SelectedTile == tile) CloseDetail();
        ApplyFilter(); // rebuild the (filtered) grid in one pass. Reliable virtualized refresh
    }

    private bool _loadingGames;

    public async Task LoadAsync(bool keepSelection = false)
    {
        if (_loadingGames) return;
        _loadingGames = true;
        if (!keepSelection || !HasItems) IsLoading = true;
        try
        {
            string? steamPath = _steam.EffectivePath;
            if (steamPath is null)
            {
                _all = [];
                ApplyFilter();
                SetEmpty(Resources.Strings.Manage_Empty_NoSteam);
                return;
            }

            string dir = Path.Combine(steamPath, "config", "stplug-in");
            if (!Directory.Exists(dir))
            {
                _all = [];
                ApplyFilter();
                SetEmpty(Resources.Strings.Manage_Empty_NoLuas);
                return;
            }

            await _appList.EnsureLoadedAsync();

            var tiles = await Task.Run(() =>
                LuaInstaller.EnumerateInstalled(dir) // shared scan rule (skips Steamtools.lua etc.)
                    .Select(f =>
                    {
                        var info = new FileInfo(f.Path);
                        string? name = _appList.GetName(f.AppId) ?? ParseLuaName(f.Path) ?? _appInfo.GetCached(f.AppId)?.Name;
                        bool placeholder = name is null;
                        var added = info.LastWriteTime > info.CreationTime ? info.LastWriteTime : info.CreationTime;
                        return new LuaTileViewModel(f.AppId, f.Path, added, name ?? string.Format(Resources.Strings.Common_AppFallback, f.AppId), placeholder);
                    })
                    .OrderByDescending(t => t.AddedAt)
                    .ToList());

            if (keepSelection)
            {
                var previous = _all.ToDictionary(tile => tile.AppId);
                for (int i = 0; i < tiles.Count; i++)
                {
                    var fresh = tiles[i];
                    if (!previous.TryGetValue(fresh.AppId, out var old)) continue;
                    if (old.FilePath == fresh.FilePath && old.AddedAt == fresh.AddedAt)
                        tiles[i] = old;
                    else
                        fresh.IsSelected = old.IsSelected;
                }
                if (SelectedTile is { } detail)
                {
                    var current = tiles.FirstOrDefault(tile => tile.AppId == detail.AppId);
                    if (current is null) CloseDetail();
                    else SelectedTile = current;
                }
            }
            foreach (var t in tiles) t.SelectionChanged = RecountSelection;
            _all = tiles;
            RecountSelection();
            PopulateFilterOptions();
            ApplyFilter(resetPage: !keepSelection);
            if (_all.Count == 0) SetEmpty(Resources.Strings.Manage_Empty_NoLuas);

            StartCoverPrefetch(_all);
        }
        finally
        {
            _loadingGames = false;
            IsLoading = false;
        }
    }

    private void StartCoverPrefetch(IReadOnlyList<LuaTileViewModel> tiles)
    {
        _prefetchCts?.Cancel();
        var cts = _prefetchCts = new CancellationTokenSource();
        var appids = tiles.Select(t => t.AppId).ToList();
        _ = Task.Run(async () =>
        {
            try
            {
                await Parallel.ForEachAsync(
                    appids,
                    new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cts.Token },
                    async (appid, _) =>
                    {
                        try { await LuaTileViewModel.ResolveCoverFileAsync(appid, _appInfo, _covers); }
                        catch { /* one cover failing shouldn't stop the rest */ }
                    });

                var lastUi = DateTime.MinValue;
                await _appInfo.BackfillFullDetailsAsync(appids, onProgress: () =>
                {
                    if (cts.Token.IsCancellationRequested) return;
                    if (DateTime.UtcNow - lastUi < TimeSpan.FromSeconds(2)) return;
                    lastUi = DateTime.UtcNow;
                    OnUi(() => { PopulateFilterOptions(); RefreshPendingCount(); });
                }, cts.Token);

                if (!cts.Token.IsCancellationRequested)
                    OnUi(() => { PopulateFilterOptions(); ApplyFilter(resetPage: false); });
            }
            catch (OperationCanceledException) { /* superseded by a newer load */ }
        });
    }

    private static void OnUi(Action action) => LuaToolsGui.Platform.UiThread.Invoke(action);

    [RelayCommand]
    private Task Refresh() => RefreshWithCooldownAsync(async () =>
    {
        if (!string.IsNullOrEmpty(SearchText)) SearchText = ""; // reset filter → full library visible
        await LoadAsync();
        _toast.Show(Resources.Strings.Manage_Toast_Refreshed_Title, string.Format(Resources.Strings.Manage_Toast_Refreshed_Body, _all.Count));
    });

    private void SetEmpty(string message) => EmptyMessage = message;

    private void RefreshPendingCount() =>
        PendingDetailsCount = _all.Count(t => _appInfo.GetFilterData(t.AppId) is null);

    private void ApplyFilter(bool resetPage = true)
    {
        string q = SearchText.Trim();
        bool filtersActive = HasActiveFilters;

        IEnumerable<LuaTileViewModel> result = _all;

        if (!string.IsNullOrEmpty(q)) result = result.Where(t => t.Matches(q));

        result = result.Where(t =>
        {
            var data = _appInfo.GetFilterData(t.AppId);
            t.DetailsLoaded = data is not null;
            t.UpdateReleaseLabel(_appInfo);
            if (!filtersActive) return true;             // no filter → show everything
            if (data is null) return false;              // filter active but details unknown → can't
            return MatchesFilters(data);
        });

        var list = result.ToList();
        list = SortTiles(list);

        PendingDetailsCount = _all.Count(t => _appInfo.GetFilterData(t.AppId) is null);

        EmptyMessage = _all.Count > 0
            ? Resources.Strings.Manage_Empty_NoMatch
            : Resources.Strings.Manage_Empty_NoLuas;

        SetFiltered(list, resetPage);
    }

    private bool MatchesFilters(AppFilterData d)
    {
        if (SelectedType != AnyOption &&
            !string.Equals(d.Type, SelectedType, StringComparison.OrdinalIgnoreCase)) return false;

        if (SelectedGenre != AnyOption &&
            !d.Genres.Any(g => string.Equals(g, SelectedGenre, StringComparison.OrdinalIgnoreCase))) return false;

        if (SelectedYear != AnyOption &&
            (d.ReleaseYear is null || d.ReleaseYear.Value.ToString() != SelectedYear)) return false;

        if (SelectedPrice != AnyOption)
        {
            if (SelectedPrice == "Free" && !d.IsFree) return false;
            if (SelectedPrice == "Paid" && d.IsFree) return false;
        }

        if (SelectedContent == "Hide adult" && d.IsAdult) return false;
        if (SelectedContent == "Adult only" && !d.IsAdult) return false;

        return true;
    }

    private List<LuaTileViewModel> SortTiles(List<LuaTileViewModel> tiles) => SelectedSort switch
    {
        "Name (A–Z)" => tiles.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList(),
        "Release date (newest)" => tiles
            .OrderByDescending(t => _appInfo.GetFilterData(t.AppId)?.ReleaseDate ?? DateTime.MinValue).ToList(),
        "Metacritic" => tiles
            .OrderByDescending(t => _appInfo.GetFilterData(t.AppId)?.Metacritic ?? int.MinValue).ToList(),
        "Most reviewed" => tiles
            .OrderByDescending(t => _appInfo.GetFilterData(t.AppId)?.Reviews ?? long.MinValue).ToList(),
        _ => tiles.OrderByDescending(t => t.AddedAt).ToList(), // "Recently added" (default)
    };

    [RelayCommand]
    private void ClearFilters()
    {
        SelectedType = AnyOption;
        SelectedGenre = AnyOption;
        SelectedYear = AnyOption;
        SelectedPrice = AnyOption;
        SelectedContent = AnyOption;
        OnPropertyChanged(nameof(HasActiveFilters));
        ApplyFilter();
    }

    [RelayCommand]
    private void ToggleFilterPanel() => IsFilterPanelOpen = !IsFilterPanelOpen;

    private void PopulateFilterOptions()
    {
        var types = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var genres = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var years = new SortedSet<int>();

        foreach (var t in _all)
        {
            var d = _appInfo.GetFilterData(t.AppId);
            if (d is null) continue;
            if (!string.IsNullOrWhiteSpace(d.Type)) types.Add(d.Type!);
            foreach (var g in d.Genres) genres.Add(g);
            if (d.ReleaseYear is { } y) years.Add(y);
        }

        RebuildOptionList(TypeOptions, types);
        RebuildOptionList(GenreOptions, genres);
        RebuildOptionList(YearOptions, years.OrderByDescending(y => y).Select(y => y.ToString()));
    }

    private static void RebuildOptionList(ObservableCollection<string> target, IEnumerable<string> values)
    {
        var wanted = values.ToList();
        if (target.Count == 0 || target[0] != AnyOption) target.Insert(0, AnyOption);

        for (int i = target.Count - 1; i >= 1; i--)
            if (!wanted.Contains(target[i]))
                target.RemoveAt(i);

        foreach (var v in wanted)
            if (!target.Contains(v))
                target.Add(v);
    }

    private static string? ParseLuaName(string path)
    {
        try
        {
            using var reader = new StreamReader(path);
            string? line0 = reader.ReadLine();
            string? line1 = reader.ReadLine();
            if (line0 is not null && line1 is not null &&
                line0.Contains("Created by", StringComparison.OrdinalIgnoreCase) &&
                line1.StartsWith("--"))
            {
                string name = line1.TrimStart('-', ' ').Trim();
                return string.IsNullOrWhiteSpace(name) ? null : name;
            }
        }
        catch { /* unreadable. Fall back to appid */ }
        return null;
    }
}
