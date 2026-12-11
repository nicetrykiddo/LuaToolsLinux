namespace LuaToolsGui.Services;

internal static class SlsConfigReloadProbe
{
    internal static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".SLSsteam.log");

    internal static long? Snapshot(string? path = null)
    {
        try { return new FileInfo(path ?? DefaultPath).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static bool HasReloadSince(long position, string? path = null)
    {
        try
        {
            using var stream = new FileStream(path ?? DefaultPath, FileMode.Open,
                FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (position > stream.Length) return false;
            stream.Seek(Math.Max(position, 0), SeekOrigin.Begin);
            using var reader = new StreamReader(stream);
            string? line;
            while ((line = reader.ReadLine()) is not null)
                if (line.Contains("Config reloaded!", StringComparison.Ordinal))
                    return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return false;
    }

    // The config watcher applies YAML changes. The separate SLS API script reload
    // can re-enter the native plugin while its file watcher is active.
    internal static async Task<bool> ConfirmConfigAsync(long? start, bool configurationChanged,
        CancellationToken ct, string? logPath = null, TimeSpan? acknowledgmentTimeout = null)
    {
        ct.ThrowIfCancellationRequested();
        if (!configurationChanged) return true;
        if (start is { } position) return await WaitAsync(position, ct, logPath, acknowledgmentTimeout);

        // Some sessions do not write the log. Give the config watcher its usual
        // head start and let the Steam install probe verify actual progress.
        await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        return true;
    }

    internal static async Task<bool> WaitAsync(long position, CancellationToken ct,
        string? logPath = null, TimeSpan? timeout = null)
    {
        DateTimeOffset until = DateTimeOffset.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        do
        {
            ct.ThrowIfCancellationRequested();
            if (HasReloadSince(position, logPath)) return true;
            if (DateTimeOffset.UtcNow >= until) return false;
            await Task.Delay(TimeSpan.FromMilliseconds(150), ct);
        } while (true);
    }
}
