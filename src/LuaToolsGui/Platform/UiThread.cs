using System;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace LuaToolsGui.Platform;

/// <summary>
/// Cross-platform UI-thread marshaling. On the Avalonia build this forwards to the UI dispatcher;
/// keeps DownloadQueue / ManifestJobFactory / HttpServerService free of UI-framework references.
/// </summary>
public static class UiThread
{
    public static bool CheckAccess() =>
        Dispatcher.UIThread.CheckAccess();

    public static void Invoke(Action action) =>
        Dispatcher.UIThread.Invoke(action);

    public static T Invoke<T>(Func<T> func) =>
        Dispatcher.UIThread.Invoke(func);

    /// <summary>Post fire-and-forget work to the UI thread.</summary>
    public static void Post(Action action) =>
        Dispatcher.UIThread.Post(action);

    /// <summary>Awaitable UI-thread hop; equivalent to InvokeAsync with Background priority.</summary>
    public static Task InvokeAsync(Action action) =>
        CheckAccess() ? RunHere(action) : Dispatcher.UIThread.InvokeAsync(action).GetTask();

    private static Task RunHere(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    /// <summary>Awaitable UI-thread hop for an async delegate.</summary>
    public static Task InvokeAsync(Func<Task> action) =>
        CheckAccess() ? action() : Dispatcher.UIThread.InvokeAsync(action);
}
