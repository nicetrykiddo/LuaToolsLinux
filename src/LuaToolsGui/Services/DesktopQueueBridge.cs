using System.Text.Json;

namespace LuaToolsGui.Services;

/// <summary>Private per-user IPC for controlling a desktop-owned download from Steam.</summary>
internal static class DesktopQueueBridge
{
    internal sealed record Command(string Operation, string ItemId, long CreatedAtMs = 0,
        long AppId = 0, string? FixId = null, string? Slot = null,
        string? GameName = null, string? FixTitle = null, string? FileName = null,
        string? RequestId = null, long[]? DepotIds = null);

    internal enum FixDispatch { Rejected = 1, Queued, AlreadyQueued, Unconfirmed }
    internal static string DirectoryPath => Path.Combine(AppPaths.DataDir, "queue-commands");

    internal static bool Valid(Command command) =>
        (command.Operation is "cancel" or "pause" or "resume" or "retry" or "remove" &&
         command.ItemId is { Length: 32 } id && id.All(Uri.IsHexDigit))
        || (command.Operation == "import-depot" &&
            command.AppId is > 0 and <= uint.MaxValue &&
            command.ItemId is { Length: 32 } historyId && historyId.All(Uri.IsHexDigit))
        || (command.Operation == "queue-depot" &&
            command.AppId is > 0 and <= uint.MaxValue &&
            command.DepotIds is { Length: >= 1 and <= 32 } ids &&
            ids.All(id => id is > 0 and <= uint.MaxValue) &&
            ids.Distinct().Count() == ids.Length)
        || (command.Operation == "queue-fix" &&
            command.AppId is > 0 and <= uint.MaxValue &&
            command.FixId is { Length: > 0 and <= 128 } &&
            command.Slot is "manifest" or "fix" &&
            command.GameName is { Length: > 0 and <= 200 } &&
            command.FixTitle is { Length: > 0 and <= 200 } &&
            command.FileName is { Length: > 0 and <= 200 } and not ("." or "..") &&
            Path.GetFileName(command.FileName) == command.FileName);

    internal static bool Send(Command command, string? directory = null) =>
        Send(command with { RequestId = null }, directory ?? DirectoryPath, Guid.NewGuid().ToString("N"));

    private static bool Send(Command command, string directory, string requestId)
    {
        if (!Valid(command)) return false;
        string temp = Path.Combine(directory, requestId + ".tmp");
        try
        {
            PrepareDirectory(directory);
            var stamped = command with { CreatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
            File.WriteAllText(temp, JsonSerializer.Serialize(stamped));
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temp, Path.ChangeExtension(temp, ".json"));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { return false; }
        finally { TryDelete(temp); }
    }

    internal static async Task<FixDispatch> SendFixAsync(Command command, CancellationToken ct,
        string? directory = null, TimeSpan? timeout = null)
    {
        ct.ThrowIfCancellationRequested();
        if (command.Operation is not ("queue-fix" or "queue-depot" or "import-depot") || !Valid(command))
            return FixDispatch.Rejected;
        directory ??= DirectoryPath;
        string id = Guid.NewGuid().ToString("N");
        string receipt = Path.Combine(directory, id + ".receipt");
        bool sent = false;

        try
        {
            PrepareDirectory(directory);
            using (var file = new FileStream(receipt, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                if (OperatingSystem.IsLinux())
                    File.SetUnixFileMode(receipt, UnixFileMode.UserRead | UnixFileMode.UserWrite);

            if (!Send(command with { RequestId = id }, directory, id)) return FixDispatch.Rejected;
            sent = true;

            long until = Environment.TickCount64 + (long)(timeout ?? TimeSpan.FromMilliseconds(1500)).TotalMilliseconds;
            do
            {
                ct.ThrowIfCancellationRequested();
                using (var file = new FileStream(receipt, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    int result = file.ReadByte();
                    if (result is >= (int)FixDispatch.Rejected and <= (int)FixDispatch.AlreadyQueued)
                        return (FixDispatch)result;
                }
                await Task.Delay(75, ct);
            } while (Environment.TickCount64 < until);
            return FixDispatch.Unconfirmed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { return sent ? FixDispatch.Unconfirmed : FixDispatch.Rejected; }
        finally { TryDelete(receipt); }
    }

    internal static void Reply(Command request, FixDispatch result, string? directory = null)
    {
        if (request.RequestId is not { Length: 32 } id || !id.All(Uri.IsHexDigit)) return;
        string receipt = Path.Combine(directory ?? DirectoryPath, id + ".receipt");
        try
        {
            // The sender owns this file. Opening an existing receipt prevents an abandoned
            // request from leaving a new reply file after its sender stops waiting.
            using var file = new FileStream(receipt, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            file.WriteByte((byte)result);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void PrepareDirectory(string directory)
    {
        Directory.CreateDirectory(directory);
        if (OperatingSystem.IsLinux())
            File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite |
                UnixFileMode.UserExecute);
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static Command[] Receive(string? directory = null, long? nowMs = null)
    {
        directory ??= DirectoryPath;
        if (!Directory.Exists(directory)) return [];
        var commands = new List<Command>();
        try
        {
            foreach (string file in Directory.EnumerateFiles(directory, "*.json").Take(64))
            {
                try
                {
                    if (new FileInfo(file).Length > 4096) continue;
                    using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None);
                    var item = JsonSerializer.Deserialize<Command>(stream);
                    if (item is null || !Valid(item) ||
                        (item.RequestId is not null && item.RequestId != Path.GetFileNameWithoutExtension(file)))
                        continue;
                    long age = (nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) - item.CreatedAtMs;
                    if (age is >= -5000 and <= 30000) commands.Add(item);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                    JsonException or NotSupportedException) { }
                finally { TryDelete(file); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return commands.ToArray();
    }
}
