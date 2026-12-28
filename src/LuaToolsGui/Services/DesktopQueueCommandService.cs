using LuaToolsGui.Platform;
using LuaToolsGui.Services.Downloads;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LuaToolsGui.Services;

/// <summary>Desktop keeps authority over scheduling; Steam sends only validated local requests.</summary>
internal sealed class DesktopQueueCommandService(DownloadQueue queue,
    ManifestJobFactory jobs, SteamService steam, SteamDepotInfo depotInfo,
    DepotDownloaderService downloader, SteamLibraryService library, CacheService cache,
    ILogger<DesktopQueueCommandService> logger) : IHostedService
{
    private readonly CancellationTokenSource _stop = new();
    private Task? _task;
    private Task? _depotImport;
    private readonly SemaphoreSlim _depotImportGate = new(1, 1);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _task = Task.Run(() => RunAsync(_stop.Token));
        return Task.CompletedTask;
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var requests = DesktopQueueBridge.Receive();
                // Resolve depot metadata off the UI dispatcher. Only the final
                // enqueue touches the UI-owned scheduler.
                foreach (var request in requests.Where(r => r.Operation == "queue-depot"))
                    await QueueDepotAsync(request, ct);
                if (requests.Any(r => r.Operation != "queue-depot"))
                    await UiThread.InvokeAsync(() =>
                    {
                        foreach (var request in requests.Where(r => r.Operation != "queue-depot"))
                        {
                            if (request.Operation == "queue-fix")
                            {
                                QueueFix(request);
                                continue;
                            }
                            if (request.Operation == "import-depot")
                            {
                                QueueDepotImport(request);
                                continue;
                            }
                            var item = queue.Items.FirstOrDefault(i => i.Id == request.ItemId);
                            if (item is null) continue;
                            switch (request.Operation)
                            {
                                case "cancel": queue.Cancel(item); break;
                                case "pause": queue.Pause(item); break;
                                case "resume": queue.Resume(item); break;
                                case "retry" when item.Status is DownloadStatus.Failed or DownloadStatus.Cancelled:
                                    queue.Retry(item);
                                    break;
                                case "remove": queue.Remove(item); break;
                            }
                        }
                    });
                await Task.Delay(350, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Steam download control bridge error");
                try { await Task.Delay(1000, ct); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private async Task QueueDepotAsync(DesktopQueueBridge.Command request, CancellationToken ct)
    {
        var outcome = DesktopQueueBridge.FixDispatch.Rejected;
        try
        {
            var lua = OverlayDepotCatalog.ReadLua(steam, request.AppId);
            var info = await depotInfo.GetAsync(request.AppId, ct);
            if (lua?.BaseAppId != request.AppId || info is null || request.DepotIds is null)
                return;
            var selected = OverlayDepotCatalog.ValidateSelection(lua, info, request.DepotIds);
            if (selected is null) return;
            var keys = downloader.ResolveKeys(request.AppId, lua);
            if (selected.Any(d => !keys.ContainsKey(d.DepotId))) return;

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string downloads = Path.Combine(home, "Downloads");
            if (!Directory.Exists(downloads)) downloads = home;
            string outDir = LuaToolsGui.ViewModels.BuildsViewModel.DefaultDepotFolder(
                downloads, request.AppId, null);

            await UiThread.InvokeAsync(() =>
            {
                var job = jobs.CreateDepotJob(request.AppId, request.AppId.ToString(),
                    selected, outDir, selectedKeys: keys);
                outcome = ReferenceEquals(queue.Enqueue(job).Job, job)
                    ? DesktopQueueBridge.FixDispatch.Queued
                    : DesktopQueueBridge.FixDispatch.AlreadyQueued;
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not queue Steam overlay depots for app {AppId}", request.AppId);
        }
        finally { DesktopQueueBridge.Reply(request, outcome); }
    }

    internal static bool SharesSteamOverlayCgroup(string? procCgroup) =>
        procCgroup is not null && procCgroup.Split('\n').Any(line =>
            line.Contains("/luatools-steam-session.service", StringComparison.Ordinal));

    /// <summary>Accept an explicit Steam overlay confirmation, then do the file
    /// handoff in the existing desktop worker. The overlay service can stop when
    /// Steam shuts down; it must NEVER own this long-running filesystem operation.</summary>
    private void QueueDepotImport(DesktopQueueBridge.Command request)
    {
        var result = DesktopQueueBridge.FixDispatch.Rejected;
        bool locked = false;
        try
        {
            if (!DesktopQueueBridge.Valid(request) || request.Operation != "import-depot")
                return;
            // An older overlay may have launched a child worker in its own
            // service group. Closing Steam stops the overlay service, so it
            // would SIGTERM this child mid-move. Refuse instead of risking loss.
            if (OperatingSystem.IsLinux() && File.Exists("/proc/self/cgroup") &&
                SharesSteamOverlayCgroup(File.ReadAllText("/proc/self/cgroup")))
            {
                cache.RecordDepotHandoffMessage(request.ItemId, request.AppId,
                    "Transfer worker is tied to Steam's overlay service. Start LuaTools independently (minimized), then retry.");
                return;
            }
            if (!_depotImportGate.Wait(0))
            {
                result = DesktopQueueBridge.FixDispatch.AlreadyQueued;
                return;
            }
            locked = true;
            if (queue.Items.Any(item => item.IsActive))
            {
                cache.RecordDepotHandoffMessage(request.ItemId, request.AppId,
                    "Wait for current downloads to finish before transferring files to Steam.");
                return;
            }
            var record = cache.GetDownloadHistory().FirstOrDefault(record =>
                record.Id == request.ItemId && record.AppId == request.AppId &&
                record.Kind == nameof(DownloadKind.Depot) &&
                record.Status == nameof(DownloadStatus.Completed) &&
                DepotDownloaderService.HasDownloadedContent(record.RevealPath));
            if (record is null) return;
            // Resolve the install from Steam's own appmanifest; reject fully
            // installed games, duplicates and absent install locations.
            string destination = DepotSteamImport.ResolveDestination(library, request.AppId);
            _depotImport = Task.Run(async () =>
            {
                try { await ImportDepotToSteamAsync(record, destination); }
                finally { _depotImportGate.Release(); }
            });
            locked = false;
            result = DesktopQueueBridge.FixDispatch.Queued;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Steam overlay handoff rejected for app {AppId}", request.AppId);
            try { cache.RecordDepotHandoffMessage(request.ItemId, request.AppId, ex.Message); }
            catch (Exception) { }
        }
        finally
        {
            if (locked) _depotImportGate.Release();
            DesktopQueueBridge.Reply(request, result);
        }
    }

    private async Task ImportDepotToSteamAsync(DownloadHistoryRecord record, string originalDestination)
    {
        bool steamWasRunning = SteamService.IsSteamRunning();
        bool completed = false;
        try
        {
            // Allow the IPC receipt to reach Steam before it begins closing.
            await Task.Delay(700);
            await Task.Run(() =>
            {
                if (SteamService.IsSteamRunning()) steam.StopSteam();
                if (SteamService.IsSteamRunning())
                    throw new IOException("Steam is still running. No game files were moved.");
                string current = DepotSteamImport.ResolveDestination(library, record.AppId);
                if (!string.Equals(current, originalDestination, OperatingSystem.IsWindows()
                    ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                    throw new IOException("Steam changed its install location. No files were moved.");
                DepotSteamImport.MoveFiles(record.RevealPath!, current);
            });
            // The handoff is NOT an install. Steam must still validate the files.
            await UiThread.InvokeAsync(() =>
            {
                var history = queue.History.FirstOrDefault(item => item.Id == record.Id);
                if (history is not null)
                    queue.MarkDepotHistoryImported(history, originalDestination);
                else cache.MarkDepotHistoryImported(record.Id, originalDestination);
            });
            completed = true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Steam depot handoff failed for app {AppId}", record.AppId);
            try { cache.RecordDepotHandoffMessage(record.Id, record.AppId,
                "Steam transfer failed: " + ex.Message); }
            catch (Exception) { }
        }
        finally
        {
            // Steam is restored even after a failed or partial transfer, never
            // left closed because of an exception in the copy/metadata operation.
            if ((steamWasRunning || completed) && !SteamService.IsSteamRunning())
            {
                try
                {
                    if (!steam.StartSteam())
                        logger.LogWarning("Steam did not reopen after depot transfer for {AppId}", record.AppId);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Could not restart Steam after depot transfer for {AppId}", record.AppId);
                }
            }
        }
    }

    private void QueueFix(DesktopQueueBridge.Command request)
    {
        var result = DesktopQueueBridge.FixDispatch.Rejected;
        try
        {
            var job = jobs.CreateDenuvoJob(request.FixId!, request.Slot!, request.FileName!,
                request.AppId, request.GameName!, request.FixTitle!);
            result = ReferenceEquals(queue.Enqueue(job).Job, job)
                ? DesktopQueueBridge.FixDispatch.Queued
                : DesktopQueueBridge.FixDispatch.AlreadyQueued;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not queue Steam fix request for app {AppId}", request.AppId);
        }
        finally { DesktopQueueBridge.Reply(request, result); }
    }

    public async Task StopAsync(CancellationToken ct)
    {
        _stop.Cancel();
        if (_task is null) return;
        try { await _task.WaitAsync(TimeSpan.FromSeconds(3), ct); }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException) { }
    }
}
