using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LuaToolsLinux;

internal sealed class FixRecord
{
    public long AppId { get; set; }
    public string FixId { get; set; } = "";
    public string AppliedAt { get; set; } = "";
    public List<FixRecordEntry> Files { get; set; } = [];
}

internal sealed class FixRecordEntry
{
    public string RelativePath { get; set; } = "";
    public string Action { get; set; } = "";
    public string? BackupPath { get; set; }
    public string? HashBefore { get; set; }
    public string? HashAfter { get; set; }
}

internal sealed record FixPreview(string GamePath, int Added, int Modified, long TotalBytes);
internal sealed record FixResult(bool Success, string Message, string? RecordPath = null);

internal sealed class GameFixInstaller(string steamRoot)
{
    private const long MaxFileBytes = 2L * 1024 * 1024 * 1024;
    private const long MaxBackupBytes = 8L * 1024 * 1024 * 1024;
    private const long MaxArchiveBytes = 4L * 1024 * 1024 * 1024;
    private const int MaxEntries = 4096;
    private const string FixDirectory = ".luatools-fix";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private sealed record Planned(string Relative, string Target, ZipArchiveEntry Source, bool Existing);

    private static string Key(string fixId)
    {
        if (string.IsNullOrWhiteSpace(fixId) || fixId.Length > 96)
            throw new ArgumentException("Fix identifier is missing or too long.");
        string safe = Regex.Replace(fixId, "[^a-zA-Z0-9._-]", "_");
        if (safe.Length == 0 || safe is "." or ".." || safe.StartsWith('.'))
            throw new ArgumentException("Invalid fix identifier.");
        return safe;
    }

    private string GameFolder(string appId)
    {
        if (!SteamLibrary.IsSteamRoot(steamRoot) || !SteamLibrary.IsAppId(appId))
            throw new ArgumentException("Select a valid Steam installation and game ID.");
        var game = SteamLibrary.ReadInstalled(steamRoot).Games.FirstOrDefault(g => g.AppId == appId && g.IsInstalled);
        if (game?.InstallPath is null)
            throw new DirectoryNotFoundException("This game is not installed in any configured Steam library.");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(game.InstallPath));
    }

    private static bool IsLink(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private static string Inside(string root, string relative)
    {
        string path = relative.Replace('\\', '/');
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith('/') ||
            path.Contains('\0') || path.Contains(':') || path.Contains("//"))
            throw new InvalidDataException("Unsafe archive path: " + relative);
        var segments = path.Split('/');
        if (segments.Any(p => p is "." or ".." or "" || p.Any(char.IsControl)))
            throw new InvalidDataException("Unsafe archive path: " + relative);
        if (segments[0].Equals(FixDirectory, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Archive may not overwrite the fix journal.");
        var full = Path.GetFullPath(Path.Combine(root, Path.Combine(segments)));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("Archive path escapes the game folder.");
        string current = root;
        foreach (var part in segments)
        {
            current = Path.Combine(current, part);
            if (IsLink(current))
                throw new InvalidDataException("Archive path passes through a symbolic link: " + relative);
        }
        return full;
    }

    private static List<Planned> Plan(ZipArchive archive, string gameDir)
    {
        var plan = new List<Planned>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            if ((entry.ExternalAttributes >> 16 & 0xF000) == 0xA000)
                throw new InvalidDataException("Archive contains symbolic links.");
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) continue;
            if (plan.Count >= MaxEntries) throw new InvalidDataException("Too many files in the fix archive.");
            if (entry.Length > MaxFileBytes || entry.Length < 0)
                throw new InvalidDataException("A fix file exceeds the 2 GiB limit.");
            total = checked(total + entry.Length);
            if (total > MaxArchiveBytes)
                throw new InvalidDataException("The uncompressed fix archive exceeds 4 GiB.");
            var rel = entry.FullName.Replace('\\', '/');
            var target = Inside(gameDir, rel);
            if (!names.Add(rel))
                throw new InvalidDataException("Archive has duplicate file paths: " + rel);
            if (Directory.Exists(target))
                throw new InvalidDataException("An archive file would overwrite a game directory.");
            plan.Add(new Planned(rel, target, entry, File.Exists(target)));
        }
        if (plan.Count == 0) throw new InvalidDataException("Archive contains no files.");
        return plan;
    }

    private static string RecordPath(string folder, string fixId) =>
        Path.Combine(folder, FixDirectory, Key(fixId) + ".json");

    public FixPreview Preview(string appId, string fixId, string archivePath)
    {
        _ = Key(fixId);
        var gameDir = GameFolder(appId);
        using var archive = ZipFile.OpenRead(archivePath);
        var plan = Plan(archive, gameDir);
        return new(gameDir, plan.Count(p => !p.Existing), plan.Count(p => p.Existing),
            plan.Sum(p => p.Source.Length));
    }

    private static void StoreRecord(string recordPath, FixRecord record)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(record, JsonOptions);
        using var stream = new MemoryStream(json);
        SafeFiles.WriteReplace(stream, recordPath, 4 * 1024 * 1024);
    }

    public FixResult Apply(string appId, string fixId, string archivePath)
    {
        string? recordPath = null;
        string? backupRoot = null;
        string? stageRoot = null;
        bool journalCommitted = false;
        try
        {
            var game = GameFolder(appId);
            string key = Key(fixId);
            recordPath = RecordPath(game, fixId);
            string fixRoot = Path.Combine(game, FixDirectory);
            backupRoot = Path.Combine(fixRoot, key);
            if (File.Exists(recordPath) || Directory.Exists(backupRoot))
                return new(false, "This fix has an existing journal or backups. Revert it before applying again.", recordPath);
            using var archive = ZipFile.OpenRead(archivePath);
            var plan = Plan(archive, game);
            Directory.CreateDirectory(fixRoot);
            stageRoot = Path.Combine(fixRoot, ".staging-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stageRoot);
            Directory.CreateDirectory(backupRoot);
            var record = new FixRecord
            {
                AppId = long.Parse(appId),
                FixId = fixId,
                AppliedAt = DateTimeOffset.UtcNow.ToString("O")
            };
            foreach (var item in plan)
            {
                var staged = Path.Combine(stageRoot, item.Relative.Replace('/', Path.DirectorySeparatorChar));
                using (var source = item.Source.Open())
                    SafeFiles.WriteReplace(source, staged, MaxFileBytes);
                string? backup = item.Existing ? key + "/" + item.Relative + ".bak" : null;
                string? hashBefore = null;
                if (backup is not null)
                {
                    string backupPath = Path.Combine(fixRoot, backup.Replace('/', Path.DirectorySeparatorChar));
                    SafeFiles.CopyReplace(item.Target, backupPath, MaxBackupBytes);
                    hashBefore = BuildStore.Hash(backupPath);
                    if (BuildStore.Hash(item.Target) != hashBefore)
                        throw new IOException("Game file changed while making its backup: " + item.Relative);
                }
                record.Files.Add(new FixRecordEntry
                {
                    RelativePath = item.Relative,
                    Action = item.Existing ? "modified" : "added",
                    BackupPath = backup,
                    HashBefore = hashBefore,
                    HashAfter = BuildStore.Hash(staged)
                });
            }

            StoreRecord(recordPath, record);
            journalCommitted = true;
            foreach (var item in plan)
            {
                Inside(game, item.Relative);
                var staged = Path.Combine(stageRoot, item.Relative.Replace('/', Path.DirectorySeparatorChar));
                SafeFiles.CopyReplace(staged, item.Target, MaxFileBytes);
            }
            return new(true, $"Applied {plan.Count} fix files to {game}. Backups are saved for reverting.", recordPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or OverflowException or System.Security.SecurityException)
        {
            AppPaths.Log(ex);
            if (journalCommitted)
            {
                var rollback = Revert(appId, fixId);
                return new(false, rollback.Success ?
                    "Fix apply failed and its changes were rolled back: " + ex.Message :
                    "Fix apply failed. Automatic rollback was incomplete. Journal retained: " + rollback.Message,
                    recordPath);
            }
            return new(false, "Fix was not applied: " + ex.Message);
        }
        finally
        {
            if (stageRoot is not null)
            {
                try { if (Directory.Exists(stageRoot)) Directory.Delete(stageRoot, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppPaths.Log(ex); }
            }
            if (!journalCommitted && backupRoot is not null)
            {
                try { if (Directory.Exists(backupRoot)) Directory.Delete(backupRoot, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppPaths.Log(ex); }
            }
        }
    }

    public FixResult Revert(string appId, string fixId)
    {
        try
        {
            var game = GameFolder(appId);
            string key = Key(fixId);
            string path = RecordPath(game, fixId);
            if (!File.Exists(path)) return new(false, "No fix journal found.");
            if (new FileInfo(path).Length > 4 * 1024 * 1024)
                return new(false, "Fix journal is too large.");
            var record = JsonSerializer.Deserialize<FixRecord>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidDataException("Fix journal cannot be parsed.");
            if (record.AppId != long.Parse(appId) || record.FixId != fixId)
                throw new InvalidDataException("Fix journal belongs to another game or fix.");
            string root = Path.Combine(game, FixDirectory);
            var all = new List<(FixRecordEntry Entry, string Target, string? Backup)>();
            var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in record.Files)
            {
                var target = Inside(game, item.RelativePath);
                if (!unique.Add(target)) throw new InvalidDataException("Duplicate path in fix journal.");
                string? backup = null;
                if (item.Action == "modified")
                {
                    if (string.IsNullOrEmpty(item.BackupPath) ||
                        !item.BackupPath.Replace('\\', '/').StartsWith(key + "/", StringComparison.Ordinal))
                        throw new InvalidDataException("Invalid backup path in fix journal.");
                    string backupRel = item.BackupPath.Replace('\\', '/');
                    if (!backupRel.Equals(key + "/" + item.RelativePath + ".bak", StringComparison.Ordinal))
                        throw new InvalidDataException("Fix backup path does not match the game file.");
                    backup = Path.GetFullPath(Path.Combine(root, backupRel.Replace('/', Path.DirectorySeparatorChar)));
                    bool backupContained = backup.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal);
                    bool backupLinked = IsLink(backup);
                    bool backupExists = File.Exists(backup);
                    if (!backupContained || backupLinked || !backupExists)
                        throw new InvalidDataException($"A backup is missing or unsafe: {backupRel}; contained={backupContained}, linked={backupLinked}, exists={backupExists}, location={backup}");
                    if (item.HashBefore is not null && BuildStore.Hash(backup) != item.HashBefore)
                        throw new InvalidDataException("A fix backup failed its hash check.");
                    if (!File.Exists(target) ||
                        (item.HashBefore is not null && item.HashAfter is not null &&
                         BuildStore.Hash(target) is var hash && hash != item.HashBefore && hash != item.HashAfter))
                        throw new InvalidDataException("Game file changed since applying the fix: " + item.RelativePath);
                }
                else if (item.Action == "added")
                {
                    if (File.Exists(target) && (item.HashAfter is null || BuildStore.Hash(target) != item.HashAfter))
                        throw new InvalidDataException("Added file changed since applying the fix: " + item.RelativePath);
                }
                else throw new InvalidDataException("Unknown fix action in journal.");
                all.Add((item, target, backup));
            }

            foreach (var (item, target, backup) in all)
            {
                Inside(game, item.RelativePath);
                if (backup is not null) SafeFiles.CopyReplace(backup, target, MaxBackupBytes);
                else if (File.Exists(target)) File.Delete(target);
            }
            File.Delete(path);
            var backDir = Path.Combine(root, key);
            if (Directory.Exists(backDir)) Directory.Delete(backDir, recursive: true);
            return new(true, $"Reverted {all.Count} files for {fixId}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or JsonException or System.Security.SecurityException)
        {
            AppPaths.Log(ex);
            return new(false, "Could not fully revert the fix: " + ex.Message);
        }
    }

    public bool IsApplied(string appId, string fixId)
    {
        try { return File.Exists(RecordPath(GameFolder(appId), fixId)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            AppPaths.Log(ex);
            return false;
        }
    }
}
