using System.Text.Json;

namespace LuaToolsLinux;

internal sealed record StoredSession(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt, string? Email);

internal sealed class SessionStore(string? path = null)
{
    private readonly string sessionPath = path ?? Path.Combine(AppPaths.ConfigRoot, "session.json");
    private static readonly UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private static readonly UnixFileMode PrivateFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    public StoredSession? Load()
    {
        try
        {
            if (!File.Exists(sessionPath)) return null;
            var mode = File.GetUnixFileMode(sessionPath);
            if ((mode & ~PrivateFile) != 0)
                throw new UnauthorizedAccessException("Stored session permissions are too broad. Change the session file to mode 0600.");
            if (new FileInfo(sessionPath).LinkTarget is not null)
                throw new UnauthorizedAccessException("Stored session may not be a symbolic link.");
            var stored = JsonSerializer.Deserialize<StoredSession>(File.ReadAllText(sessionPath));
            return stored is not null &&
                !string.IsNullOrWhiteSpace(stored.AccessToken) &&
                !string.IsNullOrWhiteSpace(stored.RefreshToken) ? stored : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppPaths.Log(ex);
            return null;
        }
    }

    public void Save(StoredSession session)
    {
        string directory = Path.GetDirectoryName(sessionPath) ?? throw new ArgumentException("Session path has no directory.");
        Directory.CreateDirectory(directory);
        File.SetUnixFileMode(directory, PrivateFolder);
        var staging = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".session");
        try
        {
            using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                File.SetUnixFileMode(staging, PrivateFile);
                var data = JsonSerializer.SerializeToUtf8Bytes(session);
                output.Write(data);
                output.Flush(flushToDisk: true);
            }
            File.Move(staging, sessionPath, overwrite: true);
            File.SetUnixFileMode(sessionPath, PrivateFile);
        }
        finally
        {
            if (File.Exists(staging)) File.Delete(staging);
        }
    }

    public void Delete()
    {
        if (File.Exists(sessionPath)) File.Delete(sessionPath);
    }
}
