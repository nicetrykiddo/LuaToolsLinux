namespace LuaToolsGui.Platform;

/// <summary>
/// Cross-platform abstraction for OS-specific operations that the WPF build did via
/// Windows-only APIs (registry, DPAPI, WinForms tray, ProcessStartInfo with Windows verbs).
/// </summary>
public interface IPlatformService
{
    /// <summary>Configured data directory (Linux: ~/.config/LuaToolsGui).</summary>
    string AppDataDir { get; }

    /// <summary>Configured temp/staging directory.</summary>
    string TempDir { get; }

    /// <summary>System share/lib directory (Linux: /usr/share, /lib).</summary>
    string SystemDir { get; }

    /// <summary>Register a URI scheme handler (Linux: xdg-mime + .desktop file).</summary>
    void RegisterProtocol(string scheme, string exePath);

    /// <summary>Get the Steam install root, or null if not detected.</summary>
    string? DetectSteamPath();

    /// <summary>Open a URL / path with the default handler (Linux: xdg-open).</summary>
    void OpenUrl(string url);

    /// <summary>Reveal a file/folder in the file manager.</summary>
    bool RevealInFileManager(string path);

    /// <summary>Open a folder in the file manager; false if it doesn't exist.</summary>
    bool ShowFolder(string path);

    /// <summary>Put text on the clipboard; returns false on failure.</summary>
    bool CopyToClipboard(string? text);

    /// <summary>True while a Steam client process is running.</summary>
    bool IsSteamRunning();

    /// <summary>Kill all Steam processes; wait for exit.</summary>
    void StopSteam();

    /// <summary>Launch Steam from the given root; returns false on failure.</summary>
    bool StartSteam(string steamRoot);

    /// <summary>Name of the Steam executable inside the Steam root (win: steam.exe, linux: steam.sh).</summary>
    string SteamExeName { get; }

    /// <summary>Reveal a launch-options editor path on the current OS.</summary>
    bool ShowInExplorer(string? path);
}