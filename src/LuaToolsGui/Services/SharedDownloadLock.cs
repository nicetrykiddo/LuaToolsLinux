namespace LuaToolsGui.Services;

internal static class SharedDownloadLock
{
    private static string LockRoot => Path.Combine(AppPaths.DataDir, "locks");

    internal static Task<FileStream> AcquireAppAsync(long appId, CancellationToken ct)
    {
        return AcquireAsync(AppLockName(appId), ct);
    }

    // Download jobs for tools (such as SteamAutoCrack) have AppId 0.
    // Keep the per-app invariant for actual games, but serialize tool downloads
    // behind their own cross-process lock instead of crashing before the HTTP request.
    internal static Task<FileStream> AcquireDownloadAsync(long appId, CancellationToken ct) =>
        appId == 0 ? AcquireAsync("tool-downloads", ct) : AcquireAppAsync(appId, ct);

    internal static FileStream? TryAcquireApp(long appId)
    {
        string name = AppLockName(appId);
        try { return Open(name); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static string AppLockName(long appId)
    {
        if (appId is <= 0 or > uint.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(appId));
        return "app-" + appId;
    }

    internal static Task<FileStream> AcquireInstallAsync(CancellationToken ct) =>
        AcquireAsync("steam-metadata-write", ct);

    private static async Task<FileStream> AcquireAsync(string name, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try { return Open(name); }
            catch (IOException)
            {
                await Task.Delay(125, ct).ConfigureAwait(false);
            }
        }
    }

    private static FileStream Open(string name)
    {
        Directory.CreateDirectory(LockRoot);
        string path = Path.Combine(LockRoot, name + ".lock");
        var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }
}
