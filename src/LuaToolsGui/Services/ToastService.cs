using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using LuaToolsGui.Platform;

namespace LuaToolsGui.Services;

/// <summary>
/// App-wide bottom-right toast feedback. Thin wrapper over an in-app toast host. The presenter
/// is attached once from MainWindow. Safe to call from any thread.
/// </summary>
public class ToastService
{
    private Action<ToastRequest>? _post;

    /// <summary>Wire the presenter that hosts the toasts (called once after the window is built).</summary>
    public void Attach(Action<ToastRequest> presenter) => _post = presenter;

    /// <summary>Show a transient toast (auto-dismiss). Marshals to the UI thread; no-ops if unattached.</summary>
    public void Show(string title, string message, bool error = false)
    {
        if (_post is null) return;
        void Post() => _post(new ToastRequest(title, message, error));
        if (UiThread.CheckAccess()) Post();
        else UiThread.Invoke(Post);
    }

    /// <summary>
    /// Show a PERSISTENT toast with an action button (no auto-dismiss; user-closable).
    /// </summary>
    public void ShowAction(string title, string message, string actionLabel, Action onAction, bool error = false)
    {
        if (_post is null) return;
        void Post() => _post(new ToastRequest(title, message, error, actionLabel, onAction));
        if (UiThread.CheckAccess()) Post();
        else UiThread.Invoke(Post);
    }
}

/// <summary>Immutable payload describing a toast that the window renders.</summary>
public sealed record ToastRequest(
    string Title,
    string Message,
    bool Error = false,
    string? ActionLabel = null,
    Action? OnAction = null);