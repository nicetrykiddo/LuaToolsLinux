using System.IO;
using System.Text.RegularExpressions;

namespace LuaToolsGui.Services;

/// <summary>
/// Resolves where a Steam game is installed on disk by walking Valve's KeyValues files:
/// registry Steam root → steamapps\libraryfolders.vdf (every library, possibly across drives) →
/// per-library steamapps\appmanifest_&lt;appid&gt;.acf (the game's installdir) → common\&lt;installdir&gt;.
/// Best-effort: returns null if Steam/the game can't be located. Used to apply Denuvo "fix" zips.
/// </summary>
public partial class SteamLibraryService(SteamService steam)
{
    // "path"        "D:\\SteamLibrary"     → the library root (libraryfolders.vdf)
    // "installdir"  "Elden Ring"           → folder under steamapps\common (appmanifest_*.acf)
    // Values are quoted; backslashes are escaped (\\). One key per line.
    [GeneratedRegex(@"""path""\s*""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex PathRegex();

    [GeneratedRegex(@"""installdir""\s*""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex InstallDirRegex();

    [GeneratedRegex(@"""appid""\s*""(\d+)""", RegexOptions.IgnoreCase)]
    private static partial Regex AppIdRegex();

    [GeneratedRegex(@"""name""\s*""([^""]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex NameRegex();

    [GeneratedRegex(@"""(StateFlags|BytesToDownload|BytesDownloaded|BytesToStage|BytesStaged|SizeOnDisk)""\s*""(\d+)""",
        RegexOptions.IgnoreCase)]
    private static partial Regex InstallStateRegex();

    internal enum InstallState { NotStarted, Incomplete, Downloading, Staging, Installed }

    internal sealed record TrackedGame(long AppId, string Name, string InstallDir, bool FilesPresent,
        InstallState State, long BytesDownloaded, long BytesToDownload,
        IReadOnlyDictionary<long, string> InstalledDepots);

    /// <summary>An installed game, as its appmanifest describes it.</summary>
    public record InstalledGame(long AppId, string Name, string InstallDir);

    /// <summary>
    /// Full path to the game's install folder (…\steamapps\common\&lt;installdir&gt;) if it exists on
    /// disk, else null (game not installed / Steam not found / unreadable).
    /// </summary>
    public string? GetInstallDir(long appId)
    {
        try
        {
            string? steamRoot = steam.EffectivePath;
            if (steamRoot is null) return null;

            foreach (string library in GetLibraryRoots(steamRoot))
            {
                string acf = Path.Combine(library, "steamapps", $"appmanifest_{appId}.acf");
                if (!File.Exists(acf)) continue;

                var m = InstallDirRegex().Match(File.ReadAllText(acf));
                if (!m.Success) continue;

                string installDir = Unescape(m.Groups[1].Value);
                string? full = ResolveGameFolder(library, installDir);
                if (full is not null && Directory.Exists(full)) return full;
            }
        }
        catch { /* unreadable VDF/ACF or odd path. Treat as not found */ }
        return null;
    }

    /// <summary>
    /// Every installed game across every library, from the appmanifests. Lazy, and skips anything whose
    /// folder isn't actually on disk.
    /// </summary>
    /// <remarks>
    /// Enumerating the .acf files is the cheap part (~39 ms across three drives here); what costs is
    /// whatever the caller then does per game. Yields rather than returning a list so a caller looking
    /// for one thing can stop early.
    /// </remarks>
    public IEnumerable<InstalledGame> EnumerateInstalled() => EnumerateTracked()
        .Where(game => game.State == InstallState.Installed)
        .Select(game => new InstalledGame(game.AppId, game.Name, game.InstallDir));

    internal IEnumerable<TrackedGame> EnumerateTracked()
    {
        string? steamRoot = steam.EffectivePath;
        if (steamRoot is null) yield break;

        foreach (string library in GetLibraryRoots(steamRoot))
        {
            string steamapps = Path.Combine(library, "steamapps");
            string[] acfs;
            try
            {
                if (!Directory.Exists(steamapps)) continue;
                acfs = Directory.GetFiles(steamapps, "appmanifest_*.acf");
            }
            catch { continue; }

            foreach (string acf in acfs)
            {
                TrackedGame? game = null;
                try
                {
                    string text = File.ReadAllText(acf);

                    var idm = AppIdRegex().Match(text);
                    var dirm = InstallDirRegex().Match(text);
                    if (!idm.Success || !dirm.Success) continue;
                    if (!long.TryParse(idm.Groups[1].Value, out long appId)) continue;

                    string? full = ResolveGameFolder(library, Unescape(dirm.Groups[1].Value));
                    if (full is null) continue;

                    var nm = NameRegex().Match(text);
                    bool filesPresent = Directory.Exists(full);
                    var fields = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                    foreach (Match field in InstallStateRegex().Matches(text))
                        if (long.TryParse(field.Groups[2].Value, out long value))
                            fields.TryAdd(field.Groups[1].Value, value);

                    long downloaded = fields.GetValueOrDefault("BytesDownloaded");
                    long downloadTotal = fields.GetValueOrDefault("BytesToDownload");
                    long staged = fields.GetValueOrDefault("BytesStaged");
                    long stageTotal = fields.GetValueOrDefault("BytesToStage");
                    long size = fields.GetValueOrDefault("SizeOnDisk");
                    long flags = fields.GetValueOrDefault("StateFlags");
                    var depots = ReadInstalledDepots(text);
                    // Steam can retain a zero-byte appmanifest after an install
                    // was removed/cancelled. It may even have StateFlags=4 and
                    // a directory for another game. This is *not* a playable
                    // install, and must not hide LuaTools' Install button.
                    bool ghostInstall = flags == 4 && size == 0 &&
                        downloaded == 0 && downloadTotal == 0 &&
                        staged == 0 && stageTotal == 0 && depots.Count == 0;
                    var state = ghostInstall ? InstallState.NotStarted : InstallState.Incomplete;
                    if (downloadTotal > downloaded)
                        state = InstallState.Downloading;
                    else if (stageTotal > staged)
                        state = InstallState.Staging;
                    // Steam sets StateFlags to 4 for a fully installed app with no pending operation.
                    else if (filesPresent && flags == 4 && size > 0)
                        state = InstallState.Installed;

                    game = new TrackedGame(appId, nm.Success ? nm.Groups[1].Value : appId.ToString(),
                        full, filesPresent, state, downloaded, downloadTotal, depots);
                }
                catch { /* unreadable or malformed acf: skip this one, not the whole library */ }

                if (game is not null) yield return game;
            }
        }
    }

    private static Dictionary<long, string> ReadInstalledDepots(string manifestText)
    {
        var depots = new Dictionary<long, string>();
        Vdf? installed;
        try { installed = Vdf.Parse(manifestText).Get("AppState")?.Get("InstalledDepots"); }
        catch (FormatException) { return depots; }
        if (installed is null) return depots;

        foreach (var (key, value) in installed.Entries)
        {
            string? manifest = value.Text("manifest");
            if (long.TryParse(key, out long depotId) && depotId > 0 &&
                ulong.TryParse(manifest, out ulong manifestId) && manifestId > 0)
                depots.TryAdd(depotId, manifestId.ToString());
        }
        return depots;
    }

    /// <summary>Valid Steam libraries, deduplicated for the desktop install chooser.</summary>
    internal IReadOnlyList<string> GetAvailableLibraryRoots()
    {
        string? root = steam.EffectivePath;
        if (root is null) return [];
        return GetLibraryRoots(root).Distinct(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToArray();
    }

    /// <summary>Every Steam library root (the main install plus any added libraries).</summary>
    private static IEnumerable<string> GetLibraryRoots(string steamRoot)
    {
        // The main install is always a library.
        yield return steamRoot;

        string vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf)) yield break;

        string text;
        try { text = File.ReadAllText(vdf); } catch { yield break; }

        foreach (Match m in PathRegex().Matches(text))
        {
            string path = Unescape(m.Groups[1].Value);
            // The main root often appears here too; harmless duplicate (we just probe each).
            if (!string.Equals(path, steamRoot, StringComparison.OrdinalIgnoreCase) && Directory.Exists(path))
                yield return path;
        }
    }

    /// <summary>VDF strings escape backslashes as "\\"; collapse to a real path.</summary>
    private static string Unescape(string s) => s.Replace(@"\\", @"\");

    /// <summary>Keep a malformed appmanifest from pointing fix operations outside this library.</summary>
    internal static string? ResolveGameFolder(string library, string installDir)
    {
        try
        {
            string common = Path.GetFullPath(Path.Combine(library, "steamapps", "common"));
            string candidate = Path.GetFullPath(Path.Combine(common, installDir));
            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return candidate.StartsWith(Path.TrimEndingDirectorySeparator(common) +
                Path.DirectorySeparatorChar, comparison) ? candidate : null;
        }
        catch { return null; }
    }
}
