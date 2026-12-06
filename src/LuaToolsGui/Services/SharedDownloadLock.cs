namespace LuaToolsGui.Services;

internal static class SharedDownloadLock
{
    private static string LockRoot => Path.Combine(AppPaths.DataDir, "locks");

    internal static Task<FileStream> AcquireAppAsync(long appId, CancellationToken ct)
    {
        if (appId is <= 0 or > uint.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(appId));
        return AcquireAsync("app-" + appId, ct);
    }

    internal static Task<FileStream> AcquireInstallAsync(CancellationToken ct) =>
        AcquireAsync("steam-metadata-write", ct);

    private static async Task<FileStream> AcquireAsync(string name, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(LockRoot);
        string path = Path.Combine(LockRoot, name + ".lock");
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var stream = new FileStream(path, FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None);
                if (OperatingSystem.IsLinux())
                    File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                return stream;
            }
            catch (IOException)
            {
                await Task.Delay(125, ct).ConfigureAwait(false);
            }
        }
    }
}
