using LuaToolsGui.Platform;
using LuaToolsGui.Services.Downloads;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LuaToolsGui.Services;

/// <summary>Desktop keeps authority over scheduling; Steam sends only validated local requests.</summary>
internal sealed class DesktopQueueCommandService(DownloadQueue queue,
    ManifestJobFactory jobs, ILogger<DesktopQueueCommandService> logger) : IHostedService
{
    private readonly CancellationTokenSource _stop = new();
    private Task? _task;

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
                if (requests.Length != 0)
                    await UiThread.InvokeAsync(() =>
                    {
                        foreach (var request in requests)
                        {
                            if (request.Operation == "queue-fix")
                            {
                                QueueFix(request);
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
