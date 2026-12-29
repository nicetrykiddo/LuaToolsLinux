using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace LuaToolsGui.Services;

internal sealed class LocalSaveBackup(string steam, string data)
{
    internal static LocalSaveBackup For(SteamService steam) => new(
        steam.EffectivePath ?? throw new IOException("Steam folder not found."),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    private static readonly Regex Upload = new(
        @"^\[(?<time>\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)\] \[AppID (?<id>\d{1,10})\] Upload complete, result (?<result>.+)$",
        RegexOptions.CultureInvariant);
    private static readonly SemaphoreSlim Gate = new(1, 1);

    internal static Dictionary<uint, DateTime> Denied(string text, DateTime now)
    {
        var failed = new Dictionary<uint, DateTime>();
        foreach (var line in text.Split('\n'))
        {
            var match = Upload.Match(line.TrimEnd('\r'));
            if (!match.Success || !uint.TryParse(match.Groups["id"].Value, out var id) || id == 0 ||
                !DateTime.TryParseExact(match.Groups["time"].Value, "yyyy-MM-dd HH:mm:ss",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ||
                at > now || now - at > TimeSpan.FromHours(24)) continue;
            if (match.Groups["result"].Value == "Access Denied") failed[id] = at;
            else failed.Remove(id);
        }
        return failed;
    }

    internal async Task WatchAsync(CancellationToken ct)
    {
        var log = new FileInfo(Path.Combine(steam, "logs", "cloud_log.txt"));
        DateTime seen = DateTime.MinValue;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    log.Refresh();
                    if (log.Exists && log.LastWriteTimeUtc != seen)
                    {
                        var stamp = log.LastWriteTimeUtc;
                        using var stream = log.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        stream.Position = Math.Max(0, stream.Length - 65536);
                        using var reader = new StreamReader(stream);
                        bool retry = false;
                        foreach (var (id, at) in Denied(await reader.ReadToEndAsync(ct), DateTime.Now))
                        {
                            try { await WriteAsync(id, ct, at); }
                            catch (FileNotFoundException) { } // No supported saves for this game.
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                            {
                                Console.Error.WriteLine($"Local backup for {id}: {ex.Message}");
                                retry |= ex is IOException;
                            }
                        }
                        if (!retry) seen = stamp;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                { Console.Error.WriteLine("Local save fallback: " + ex.Message); }
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private static bool PlainFolder(string path) =>
        Directory.Exists(path) && !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    private IEnumerable<(string Path, string Label)> Sources(uint id)
    {
        var users = Path.Combine(steam, "userdata");
        if (PlainFolder(users))
        {
            var profiles = Directory.EnumerateDirectories(users)
                .Where(p => uint.TryParse(Path.GetFileName(p), out _) && PlainFolder(p)).Take(2).ToArray();
            // Never merge different Steam accounts or guess which account is active.
            if (profiles.Length == 1)
            {
                var app = Path.Combine(profiles[0], id.ToString(CultureInfo.InvariantCulture));
                if (PlainFolder(app)) yield return (Path.Combine(app, "remote"), "Steam/remote");
            }
        }
        var terraria = Path.Combine(data, "Terraria");
        if (id == 105600 && PlainFolder(terraria))
            foreach (string name in new[] { "Players", "Worlds" })
                yield return (Path.Combine(terraria, name), "Terraria/" + name);
    }

    internal async Task<string> WriteAsync(uint id, CancellationToken ct, DateTime? failure = null)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
        if (id == 0 || !Path.IsPathFullyQualified(data) || !Path.IsPathFullyQualified(steam))
            throw new IOException("Missing game or save location.");
        await Gate.WaitAsync(ct);
        string? temporary = null;
        try
        {
            var folder = data;
            foreach (var part in new[] { "LuaTools", "backups", id.ToString(CultureInfo.InvariantCulture) })
            {
                folder = Path.Combine(folder, part);
                if (new DirectoryInfo(folder).LinkTarget != null)
                    throw new IOException("Choose a backup folder without symbolic links.");
            }
            var name = failure is { } at ? $"auto-{at:yyyyMMdd-HHmmss}.zip" :
                $"manual-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.zip";
            string target = Path.Combine(folder, name);
            if (failure.HasValue && File.Exists(target)) return target;
            var options = new EnumerationOptions { RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false, MaxRecursionDepth = 24 };
            var files = Sources(id).Where(s => PlainFolder(s.Path))
                .SelectMany(s => Directory.EnumerateFiles(s.Path, "*", options)
                    .Select(file => (File: new FileInfo(file), Entry: s.Label + "/" + Path.GetRelativePath(s.Path, file))))
                .Take(10001).ToArray();
            if (files.Length == 0) throw new FileNotFoundException("No supported local saves found. Try the save manager.");
            if (files.Length > 10000 || files.Sum(f => f.File.Length) > 512L * 1024 * 1024)
                throw new InvalidDataException("Save set exceeds 512 MiB or 10,000 files. Use the save manager.");
            Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            temporary = Path.Combine(folder, Guid.NewGuid() + ".partial");
            await using (var output = new FileStream(temporary, new FileStreamOptions { Mode = FileMode.CreateNew,
                Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite }))
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
            {
                foreach (var (file, entry) in files)
                {
                    ct.ThrowIfCancellationRequested();
                    var before = (file.Length, file.LastWriteTimeUtc);
                    if (entry.Contains('\\') || file.LinkTarget != null) throw new IOException("Unsafe save path.");
                    await using var input = file.OpenRead();
                    await using var dest = zip.CreateEntry(entry, CompressionLevel.Fastest).Open();
                    await input.CopyToAsync(dest, ct);
                    file.Refresh();
                    if (!file.Exists || before != (file.Length, file.LastWriteTimeUtc))
                        throw new IOException("A save changed during backup. Close the game and retry.");
                }
            }
            File.Move(temporary, target);
            temporary = null;
            if (failure.HasValue)
                foreach (var old in Directory.EnumerateFiles(folder, "auto-*.zip")
                    .Where(p => Regex.IsMatch(Path.GetFileName(p), @"^auto-[0-9]{8}-[0-9]{6}\.zip$"))
                    .OrderDescending(StringComparer.Ordinal).Skip(5)) File.Delete(old);
            return target;
        }
        finally
        {
            Gate.Release();
            if (temporary != null)
            {
                // A failed cleanup must not hide the actual backup error. The
                // partial file contains save data, so surface the path instead
                // of silently pretending it was removed.
                try { File.Delete(temporary); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine("Local save backup left a partial file at " +
                        temporary + ": " + ex.Message);
                }
            }
        }
    }
}
