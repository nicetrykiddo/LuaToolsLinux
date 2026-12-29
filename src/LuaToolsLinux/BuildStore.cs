using System.Security.Cryptography;
using System.Text.Json;

namespace LuaToolsLinux;

internal sealed record SavedBuild(string Hash, string? BuildId, string? Source, DateTimeOffset SavedAt);

internal sealed class BuildStore(string steamRoot, string? rootOverride = null)
{
    private readonly string root = rootOverride ?? Path.Combine(AppPaths.DataRoot, "luatools-linux", "builds");

    private static void CheckId(string appId)
    {
        if (!SteamLibrary.IsAppId(appId)) throw new ArgumentException("Invalid app ID.");
    }

    private string Folder(string appId) => Path.Combine(root, appId);
    private string Live(string appId) => Path.Combine(steamRoot, "config", "stplug-in", appId + ".lua");

    public static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    public SavedBuild Save(string appId, string path, string? buildId, string? source)
    {
        CheckId(appId);
        var hash = Hash(path);
        var folder = Folder(appId);
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, hash + ".lua");
        var meta = Path.Combine(folder, hash + ".json");
        // Build snapshots contain Steam depot decryption keys. Store them
        // privately, not via File.Copy with the user's default umask.
        if (!File.Exists(copy)) SafeFiles.CopyReplace(path, copy, 16 * 1024 * 1024);
        if (OperatingSystem.IsLinux() && File.Exists(copy))
            File.SetUnixFileMode(copy, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        if (File.Exists(meta))
        {
            try
            {
                var old = JsonSerializer.Deserialize<SavedBuild>(File.ReadAllText(meta));
                if (old is not null)
                {
                    if (old.BuildId is not null || buildId is null) return old;
                    buildId = old.BuildId ?? buildId;
                }
            }
            catch (JsonException ex) { AppPaths.Log(ex); }
        }
        var entry = new SavedBuild(hash, buildId, source, DateTimeOffset.UtcNow);
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(entry);
        using var metadata = new MemoryStream(json, writable: false);
        SafeFiles.WriteReplace(metadata, meta, maxBytes: 64 * 1024);
        return entry;
    }

    public IReadOnlyList<SavedBuild> List(string appId)
    {
        CheckId(appId);
        var folder = Folder(appId);
        if (!Directory.Exists(folder)) return [];
        var entries = new List<SavedBuild>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.lua"))
        {
            var hash = Path.GetFileNameWithoutExtension(file);
            if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) continue;
            var meta = Path.Combine(folder, hash + ".json");
            try
            {
                var entry = File.Exists(meta) ? JsonSerializer.Deserialize<SavedBuild>(File.ReadAllText(meta)) : null;
                entries.Add(entry is { } valid && valid.Hash == hash
                    ? valid
                    : new SavedBuild(hash, null, null, File.GetLastWriteTimeUtc(file)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                AppPaths.Log(ex);
                entries.Add(new SavedBuild(hash, null, null, File.GetLastWriteTimeUtc(file)));
            }
        }
        return entries.OrderByDescending(e => e.SavedAt).ToArray();
    }

    public string? ActiveHash(string appId)
    {
        CheckId(appId);
        var live = Live(appId);
        return File.Exists(live) ? Hash(live) : null;
    }

    public void Activate(string appId, string hash)
    {
        CheckId(appId);
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit))
            throw new ArgumentException("Invalid build hash.");
        var source = Path.Combine(Folder(appId), hash + ".lua");
        if (!File.Exists(source) || Hash(source) != hash)
            throw new InvalidDataException("Saved build is missing or modified.");
        var live = Live(appId);
        if (File.Exists(live)) Save(appId, live, null, "Previous live build");
        SafeFiles.CopyReplace(source, live, 16 * 1024 * 1024);
    }

    public IReadOnlyList<string> Apps()
    {
        if (!Directory.Exists(root)) return [];
        return Directory.EnumerateDirectories(root).Select(Path.GetFileName)
            .Where(SteamLibrary.IsAppId).Select(s => s!).ToArray();
    }

    public IReadOnlyList<string> LiveApps()
    {
        var dir = Path.Combine(steamRoot, "config", "stplug-in");
        if (!Directory.Exists(dir)) return [];
        return Directory.EnumerateFiles(dir, "*.lua").Select(Path.GetFileNameWithoutExtension)
            .Where(SteamLibrary.IsAppId).Select(s => s!).ToArray();
    }

    public void RemoveLive(string appId)
    {
        CheckId(appId);
        var live = Live(appId);
        if (!File.Exists(live)) return;
        Save(appId, live, null, "Removed live build");
        File.Delete(live);
    }
}
