namespace LuaToolsGui.Services;

internal static class SteamInstallFailureLog
{
    private static string LogPath(string steamRoot) =>
        Path.Combine(steamRoot, "logs", "content_log.txt");

    internal static long Snapshot(string? steamRoot)
    {
        if (string.IsNullOrWhiteSpace(steamRoot)) return 0;
        try { return new FileInfo(LogPath(steamRoot)).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    internal static string? ReadFailure(string? steamRoot, long appId, long afterOffset)
    {
        if (string.IsNullOrWhiteSpace(steamRoot) || appId is <= 0 or > uint.MaxValue)
            return null;
        try
        {
            using var stream = new FileStream(LogPath(steamRoot), FileMode.Open,
                FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            // Only examine content written after the install was requested. Old failures
            // must not turn a new install attempt into a false negative.
            if (afterOffset > stream.Length) return null;
            stream.Seek(Math.Max(0, afterOffset), SeekOrigin.Begin);
            using var reader = new StreamReader(stream);
            string marker = $"Failed installing AppID {appId} (";
            string? latest = null;
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                int start = line.IndexOf(marker, StringComparison.Ordinal);
                if (start < 0) continue;
                start += marker.Length;
                int end = line.IndexOf(')', start);
                if (end <= start || end - start > 160) continue;
                string reason = line[start..end].Trim();
                if (reason.Length > 0 && reason.All(c => !char.IsControl(c)))
                    latest = reason;
            }
            return latest;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
