using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Downloads;

namespace LuaToolsGui.ViewModels;

/// <summary>
/// The Downloads page. A thin projection over <see cref="DownloadQueue"/>: it holds no download state
/// of its own, so the queue stays the single source of truth for every entry point (Add, Fixes, the
/// store plugin and the protocol handler).
/// </summary>
public partial class DownloadsViewModel : ObservableObject
{
    private readonly DownloadQueue _queue;

    private readonly ManifestJobFactory _jobs;
    private readonly SteamAutoCrackService _sac;
    private readonly ToastService _toast;
    private readonly SteamLibraryService _steamLibrary;
    private readonly SteamService _steam;
    private readonly SteamInstallCoordinator _steamInstaller;

    [ObservableProperty] private bool _isImportingDepot;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDepotImportStatus))]
    private string _depotImportStatus = "";

    public bool HasDepotImportStatus => DepotImportStatus.Length > 0;

    public DownloadsViewModel(DownloadQueue queue, ManifestJobFactory jobs, SteamAutoCrackService sac,
        ToastService toast, SteamLibraryService steamLibrary, SteamService steam,
        SteamInstallCoordinator steamInstaller)
    {
        _queue = queue;
        _jobs = jobs;
        _sac = sac;
        _toast = toast;
        _steamLibrary = steamLibrary;
        _steam = steam;
        _steamInstaller = steamInstaller;

        _queue.Items.CollectionChanged += (_, _) => RaiseCounts();
        _queue.History.CollectionChanged += (_, _) => RaiseCounts();
        _queue.StateChanged += RaiseCounts;
    }

    /// <summary>Bound directly by the view: <c>Queue.Items</c> and <c>Queue.History</c>.</summary>
    public DownloadQueue Queue => _queue;

    /// <summary>Set by App: jump to the page that owns an item's pending confirmation.</summary>
    public Action<DownloadItem>? RevealItem { get; set; }

    public bool HasItems => _queue.Items.Count > 0;
    public bool HasHistory => _queue.History.Count > 0;
    public bool IsEmpty => !HasItems;

    private void RaiseCounts()
    {
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasHistory));
        OnPropertyChanged(nameof(IsEmpty));
    }

    // ── Commands ─────────────────────────────────────────────────────

    /// <summary>
    /// Fetch SteamAutoCrack (and the .NET runtime it needs) and open it.
    /// </summary>
    /// <remarks>
    /// Goes through the queue rather than running inline: the first run pulls roughly 100 MB, which needs
    /// a progress row and a Cancel button rather than a frozen-looking window. The job's DedupeKey means
    /// repeated clicks join the running item instead of stacking up.
    /// </remarks>
    [RelayCommand]
    private async Task LaunchSteamAutoCrack()
    {
        // Already installed and runnable → open it now. Going through the queue here would flash a
        // progress row for a launch that transfers nothing AND leave a permanent history entry beside
        // the user's real game downloads, which is the whole reason this fast path exists.
        if (await _sac.TryLaunchIfReadyAsync())
        {
            _ = CheckSteamAutoCrackUpdateAsync();
            return;
        }

        // First run, or the runtime is missing: real work, so it earns a queue row.
        _queue.Enqueue(_jobs.CreateSteamAutoCrackJob());
    }

    /// <summary>Throttled background update probe. Only queues anything if a newer build actually exists.</summary>
    private async Task CheckSteamAutoCrackUpdateAsync()
    {
        // Fire-and-forget off a UI command: an unobserved fault here must never reach the user.
        try
        {
            if (_queue.FindActive("tool:steamautocrack") is not null) return; // one already in flight
            if (await _sac.IsUpdateAvailableAsync())
                _queue.Enqueue(_jobs.CreateSteamAutoCrackJob(launchWhenDone: false));
        }
        catch { /* background nicety; never surfaces */ }
    }

    /// <summary>
    /// Cancel an item. A depot download that has already written to disk asks what to do with the files
    /// first — cancelling leaves them behind otherwise, and they are not small.
    /// </summary>
    /// <remarks>
    /// Only depot downloads prompt: they are the only kind that writes a folder rather than a staged file
    /// the queue already cleans up. And only when the downloader actually used that folder, which
    /// <see cref="DepotDownloaderService.HasDownloadedContent"/> establishes from its own marker — the
    /// output directory is user-chosen and may contain unrelated files.
    /// </remarks>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task Cancel(DownloadItem item)
    {
        string? outDir = item.Job.OutputPath;
        if (item.Job.Kind is not DownloadKind.Depot
            || !DepotDownloaderService.HasDownloadedContent(outDir))
        {
            _queue.Cancel(item);
            return;
        }

        // Yes = stop and delete, No = stop and keep, Cancel = keep downloading.
        // Enter, Escape, or closing the dialog must not delete existing files.
        var choice = await LuaToolsGui.Platform.DialogService.ShowAsync(
            string.Format(Resources.Strings.Depot_Cancel_Body, ByteFormat.Size(item.BytesRead), outDir),
            Resources.Strings.Depot_Cancel_Title,
            LuaToolsGui.Platform.DialogButton.YesNoCancel,
            LuaToolsGui.Platform.DialogIcon.Warning,
            LuaToolsGui.Platform.DialogResult.Cancel);

        if (choice == LuaToolsGui.Platform.DialogResult.Cancel) return; // leave the download running
        if (!item.IsActive)
        {
            _toast.Show(Resources.Strings.Depot_Cancel_Title,
                "The download finished while the confirmation was open. No files were removed.");
            return;
        }

        _queue.Cancel(item);
        if (choice != LuaToolsGui.Platform.DialogResult.Yes) return;

        // The kill is asynchronous and the downloader holds handles on everything it pre-allocated, so
        // deleting before the item settles would just fail on a locked file.
        await item.Completion;
        if (!DepotDownloaderService.TryDeleteCreatedFiles(outDir, item.CreatedFiles))
            _toast.Show(Resources.Strings.Depot_Cancel_Title,
                string.Format(Resources.Strings.Depot_Cancel_DeleteFailed, outDir), error: true);
    }

    [RelayCommand]
    private void Retry(DownloadItem item) => _queue.Retry(item);

    /// <summary>Depot downloads only — see <see cref="DownloadItem.CanPause"/>.</summary>
    [RelayCommand]
    private void Pause(DownloadItem item) => _queue.Pause(item);

    [RelayCommand]
    private void Resume(DownloadItem item) => _queue.Resume(item);

    [RelayCommand]
    private void Remove(DownloadItem item) => _queue.Remove(item);

    // ── Row actions (right-click) ────────────────────────────────────
    // Two commands per action because RelayCommand is typed and the queue and the history list bind
    // different row types. Both funnel into the same pair of helpers so the behaviour can't diverge.

    [RelayCommand]
    private void CopyAppId(DownloadItem item) => CopyId(item.AppId);

    [RelayCommand]
    private void CopyHistoryAppId(DownloadHistoryEntry entry) => CopyId(entry.AppId);

    [RelayCommand]
    private Task ShowInFolder(DownloadItem item) => ShowAsync(item.RevealPath);

    [RelayCommand]
    private Task ShowHistoryInFolder(DownloadHistoryEntry entry) => ShowAsync(entry.Record.RevealPath);

    private void CopyId(long appId)
    {
        if (!SteamService.CopyToClipboard(appId.ToString()))
            _toast.Show(Resources.Strings.Common_CopyAppId, Resources.Strings.Err_ClipboardBusy, error: true);
    }

    /// <summary>
    /// Open the install location. The path is recorded when the job finishes, so by the time a row can be
    /// right-clicked it is either real or absent — but the user can still have deleted it since.
    /// </summary>
    private async Task ShowAsync(string? path)
    {
        if (!await Task.Run(() => SteamService.ShowInExplorer(path)))
            _toast.Show(Resources.Strings.Common_ShowInFolder,
                string.Format(Resources.Strings.Err_PathMissing, path ?? ""), error: true);
    }

    [RelayCommand]
    private void MoveUp(DownloadItem item) => _queue.Move(item, -1);

    [RelayCommand]
    private void MoveDown(DownloadItem item) => _queue.Move(item, +1);

    /// <summary>
    /// Reuse a completed depot download in the exact game directory Steam registered.
    /// No manual path selection, fake appmanifest, or overwrite of existing Steam files.
    /// Steam must be closed for the transfer; the user approves that shutdown.
    /// </summary>
    [RelayCommand]
    private async Task ImportDepotToSteam(DownloadHistoryEntry entry)
    {
        if (IsImportingDepot || !entry.CanImportToSteam) return;
        string? folder = entry.Record.RevealPath;
        if (folder is null) return;

        bool steamWasRunning = SteamService.IsSteamRunning();
        try
        {
            // Steam owns the install location. If the game is not yet registered,
            // request its installation first instead of making the user hunt for folders.
            // Never stop the user's running game merely because an appmanifest is missing.
            if (!_steamLibrary.EnumerateTracked().Any(game => game.AppId == entry.AppId))
            {
                DepotImportStatus = "Asking Steam to register the game library…";
                var registration = await _steamInstaller.StartAsync(entry.AppId);
                if (!registration.Acknowledged)
                    throw new IOException(registration.Message);
            }
            string target = DepotSteamImport.ResolveDestination(_steamLibrary, entry.AppId);
            if (SteamService.IsSteamRunning())
            {
                var confirm = await LuaToolsGui.Platform.DialogService.ShowAsync(
                    "LuaTools will close Steam normally, move the completed depot files into the library Steam selected, then reopen Steam. Existing Steam files will not be overwritten. Continue?",
                    "Use downloaded files in Steam",
                    LuaToolsGui.Platform.DialogButton.YesNo,
                    LuaToolsGui.Platform.DialogIcon.Warning,
                    LuaToolsGui.Platform.DialogResult.No);
                if (confirm != LuaToolsGui.Platform.DialogResult.Yes) return;
            }

            IsImportingDepot = true;
            DepotImportStatus = "Closing Steam and transferring downloaded files…";
            var result = await Task.Run(() =>
            {
                if (SteamService.IsSteamRunning()) _steam.StopSteam();
                if (SteamService.IsSteamRunning())
                    throw new IOException("Steam is still running. No game files were moved.");
                // Steam's appmanifest might have been changed at shutdown.
                string currentTarget = DepotSteamImport.ResolveDestination(_steamLibrary, entry.AppId);
                if (!string.Equals(target, currentTarget, OperatingSystem.IsWindows()
                        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                    throw new IOException("Steam changed the game install folder. No game files were moved.");
                return DepotSteamImport.MoveFiles(folder, currentTarget);
            });

            _queue.MarkDepotHistoryImported(entry, result.Destination);
            bool opened = _steam.StartSteam();
            if (opened)
                SteamService.OpenUrl("steam://install/" + entry.AppId);
            DepotImportStatus = "Game files transferred to Steam's library. Steam must validate the download before the game is installed.";
            _toast.Show("Steam depot handoff",
                "Transferred " + result.Moved + " files; " + result.Existing +
                " already existed in Steam. " + (opened
                    ? "Check Steam Downloads for verification."
                    : "Open Steam to validate the installation."));
        }
        catch (Exception ex)
        {
            DepotImportStatus = ex.Message;
            _toast.Show("Steam depot handoff", ex.Message, error: true);
        }
        finally
        {
            // If moving files fails after Steam shut down, never strand the user
            // without their client. Don't start Steam if it was already closed.
            if (steamWasRunning && !SteamService.IsSteamRunning())
            {
                try
                {
                    if (!_steam.StartSteam())
                        _toast.Show("Steam depot handoff", "Steam did not reopen automatically. Launch Steam normally.", error: true);
                }
                catch (Exception ex)
                {
                    _toast.Show("Steam depot handoff", "Could not restart Steam: " + ex.Message, error: true);
                }
            }
            IsImportingDepot = false;
        }
    }

    [RelayCommand]
    private async Task ClearHistory()
    {
        // The command stays busy until the user actually chooses Yes or No.
        var choice = await LuaToolsGui.Platform.DialogService.ShowAsync(
            string.Format(Resources.Strings.Downloads_ClearHistory_Confirm, _queue.History.Count),
            Resources.Strings.Downloads_Action_ClearHistory,
            LuaToolsGui.Platform.DialogButton.YesNo,
            LuaToolsGui.Platform.DialogIcon.Warning,
            LuaToolsGui.Platform.DialogResult.No); // Enter must not wipe the list

        if (choice == LuaToolsGui.Platform.DialogResult.Yes) _queue.ClearHistory();
    }

    /// <summary>
    /// Remove one history row. No confirmation: it deletes a record, not a download, and prompting per
    /// row would be tedious. The bulk Clear history above does confirm, because it cannot be undone.
    /// </summary>
    [RelayCommand]
    private void RemoveHistoryEntry(DownloadHistoryEntry entry) => _queue.RemoveHistory(entry);

    /// <summary>Jump to the page that can resolve this item (e.g. the pending overwrite confirmation).</summary>
    [RelayCommand]
    private void Review(DownloadItem item)
    {
        item.Job.OnReveal?.Invoke();
        RevealItem?.Invoke(item);
    }
}
