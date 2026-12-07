using System.Text.Json;

namespace LuaToolsGui.Services;

/// <summary>Private per-user IPC for controlling a desktop-owned download from Steam.</summary>
internal static class DesktopQueueBridge
{
    internal sealed record Command(string Operation, string ItemId, long CreatedAtMs = 0,
        long AppId = 0, string? FixId = null, string? Slot = null,
        string? GameName = null, string? FixTitle = null, string? FileName = null);
    internal static string DirectoryPath => Path.Combine(AppPaths.DataDir, "queue-commands");

    internal static bool Valid(Command command) =>
        (command.Operation is "cancel" or "pause" or "resume" or "retry" or "remove" &&
         command.ItemId is { Length: 32 } id && id.All(Uri.IsHexDigit))
        || (command.Operation == "queue-fix" &&
            command.AppId is > 0 and <= uint.MaxValue &&
            command.FixId is { Length: > 0 and <= 128 } &&
            command.Slot is "manifest" or "fix" &&
            command.GameName is { Length: > 0 and <= 200 } &&
            command.FixTitle is { Length: > 0 and <= 200 } &&
            command.FileName is { Length: > 0 and <= 200 } &&
            Path.GetFileName(command.FileName) == command.FileName);

    internal static bool Send(Command command, string? directory = null)
    {
        if (!Valid(command)) return false;
        directory ??= DirectoryPath;
        string temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            Directory.CreateDirectory(directory);
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite |
                    UnixFileMode.UserExecute);
            var stamped = command with { CreatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
            File.WriteAllText(temp, JsonSerializer.Serialize(stamped));
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temp, Path.ChangeExtension(temp, ".json"));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { return false; }
        finally { try { File.Delete(temp); } catch (IOException) { } }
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
                    if (item is null || !Valid(item)) continue;
                    long age = (nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) - item.CreatedAtMs;
                    if (age is >= -5000 and <= 30000) commands.Add(item);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                    JsonException or NotSupportedException) { }
                finally { try { File.Delete(file); } catch (IOException) { } }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return commands.ToArray();
    }
}
