using System.Text.Json;

namespace LuaToolsGui.Services;

/// <summary>Owner-only, read-only IPC snapshot of desktop jobs for the standalone Steam overlay.</summary>
internal static class DesktopQueueSnapshot
{
    internal sealed record Row(long AppId, string Title, string Kind, string Status,
        long BytesRead, long? TotalBytes, string? Message, string? Id = null);
    private sealed record Payload(long WrittenAtMs, Row[] Rows);
    internal static string DefaultPath => Path.Combine(AppPaths.DataDir, "desktop-queue.json");

    internal static void Write(IEnumerable<Row> rows, string? path = null, long? writtenAtMs = null)
    {
        path ??= DefaultPath;
        string directory = Path.GetDirectoryName(path)
            ?? throw new ArgumentException("Snapshot needs a parent directory.", nameof(path));
        Directory.CreateDirectory(directory);
        var payload = new Payload(writtenAtMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            rows.Take(100).ToArray());
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(payload));
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temporary, path, overwrite: true);
        }
        finally { try { File.Delete(temporary); } catch (IOException) { } }
    }

    internal static Row[] Read(string? path = null, long? nowMs = null)
    {
        try
        {
            path ??= DefaultPath;
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 131_072) return [];
            using var stream = File.OpenRead(path);
            var data = JsonSerializer.Deserialize<Payload>(stream);
            if (data?.Rows is null || data.Rows.Length > 100) return [];
            long age = (nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) - data.WrittenAtMs;
            if (age < -5_000 || age > 15_000) return [];
            return data.Rows.Where(row => row.AppId is >= 0 and <= uint.MaxValue &&
                !string.IsNullOrWhiteSpace(row.Title) && row.Title.Length <= 256 &&
                (row.Message is null || row.Message.Length <= 2_000)).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            JsonException or NotSupportedException or ArgumentException) { return []; }
    }

    internal static bool IsAlive(string? path = null, long? nowMs = null)
    {
        try
        {
            path ??= DefaultPath;
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 131_072) return false;
            using var stream = File.OpenRead(path);
            var value = JsonSerializer.Deserialize<Payload>(stream);
            if (value is null) return false;
            long age = (nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) - value.WrittenAtMs;
            return age is >= -5000 and <= 15000;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            JsonException or NotSupportedException or ArgumentException) { return false; }
    }

    internal static void Delete(string? path = null)
    {
        try { File.Delete(path ?? DefaultPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
