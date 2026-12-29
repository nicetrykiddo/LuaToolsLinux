using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace LuaToolsGui.Services;

/// <summary>Outcome of installing a downloaded artifact into Steam.</summary>
public record InstallResult(bool LuaInstalled, int ManifestCount, IReadOnlyList<string> Failed, string? Error)
{
    public bool AnyFailed => Failed.Count > 0 || Error is not null;
    public static InstallResult Fail(string error) => new(false, 0, [], error);
}

/// <summary>
/// Installs downloaded lua/manifest files into Steam: &lt;appid&gt;.lua → config\stplug-in,
/// *.manifest → depotcache. Best-effort per file (a locked file doesn't abort the rest).
///
/// Note the asymmetry, it is not a typo: stplug-in is under config (it is SteamTools'), depotcache is
/// NOT (it is Steam's own, a sibling of steamapps). See <c>SteamService.DepotCacheDir</c>.
///
/// When the "Auto Update Apps" setting is on (default), setManifestid() lines in the lua are
/// commented out so the app isn't pinned to a version and Steam keeps it updated. When off, the
/// lua is installed as-is (manifest pins intact). Manifest files are copied either way.
/// </summary>
public partial class LuaInstaller(SteamService steam, SettingsService settings, CacheService cache, LuaVault vault)
{
    internal bool AutoUpdate => settings.AutoUpdateApps;

    /// <summary>Raised (with the appid) whenever a lua is successfully installed, via any path (plugin,
    /// drag-drop, Add page, Fixes). The UI subscribes to refresh the library live. May fire on a
    /// background thread, so handlers must marshal to the UI thread.</summary>
    public event Action<long>? Installed;

    // "386940_18234567.lua" → "18234567". A plain "386940.lua" has no build id → null.
    [GeneratedRegex(@"^\s*\d+_(\d+)\s*$")]
    private static partial Regex BuildIdRegex();

    /// <summary>
    /// The Steam build id a lua file name declares (&lt;appid&gt;_&lt;buildid&gt;.lua), or null for a plain
    /// &lt;appid&gt;.lua. This is the ONLY place build identity comes from. The file name, whether that's a
    /// staged download (which keeps the server's Content-Disposition name) or an entry inside a zip.
    /// </summary>
    public static string? BuildIdFromFileName(string path)
    {
        // Linux/Windows separator-agnostic: a staged file dragged over from a Windows install (or a
        // zip entry) may still carry backslash path separators.
        var m = BuildIdRegex().Match(Path.GetFileNameWithoutExtension(path.Replace('\\', '/')));
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>
    /// A lua named &lt;appid&gt;_&lt;buildid&gt;.lua must keep its manifest pins, even with "Auto Update Apps"
    /// on. Those pins ARE the build. Installing it de-pinned would hand the user whatever version Steam
    /// ships today while calling it the build they picked. Same reasoning as a Denuvo fix's forceLocked.
    /// </summary>
    private static bool KeepPinsFor(string? buildId, bool forceLocked) => forceLocked || buildId is not null;

    /// <summary>
    /// Store what was just written to stplug-in. Called with the INSTALLED file (not the staged source) so
    /// the stored bytes are exactly what Steam reads, which is what makes this variant resolve as the
    /// active one.
    ///
    /// <para>
    /// A build lua (<c>&lt;appid&gt;_&lt;buildid&gt;.lua</c>) is captured as its own variant. Those
    /// accumulate, that's the point of the switcher. A plain lua instead re-points the single Default slot
    /// via <see cref="LuaVault.SyncDefaultFromLive"/>: capturing it would append a second "default" row
    /// every time a game was re-added from a different generator, which is exactly the bug this replaced.
    /// </para>
    /// </summary>
    private void CaptureInstalled(long appId, string installedPath, string? buildId, string? source)
    {
        try
        {
            if (buildId is not null)
                vault.Capture(appId, installedPath, LuaVariantKind.Build, buildId, source);
            else
                vault.SyncDefaultFromLive(appId);
        }
        catch { /* the vault is a convenience. A hiccup here must never fail an install */ }
    }

    /// <summary>Record a just-installed appid in the "recently added" list (cache.json's LoadedAppIds), so
    /// the store-page plugin can surface it in the "games added since last Steam restart" popup. Best-effort.
    /// A caching hiccup must never fail an install. Also fires <see cref="Installed"/> so the app's own
    /// Home/Manage library views refresh (this is the single chokepoint every lua install passes through).</summary>
    private void RecordLoaded(long appId)
    {
        // Stock SLSsteam does NOT discover a Steam Library app from stplug-in
        // alone. Register the base app in AdditionalApps and tag just this entry
        // for LuaTools removal. Existing manual entries stay user-owned.
        if (OperatingSystem.IsLinux() && steam.HasSlsSteam)
        {
            try
            {
                string? live = ReadInstalledLua(appId);
                var lua = live is null ? null : LuaFileParser.Parse(live, appId);
                if (lua is null || lua.BaseAppId != appId)
                    throw new InvalidDataException("Installed Lua could not be parsed for native depot synchronization.");
                bool synced = SlsNativeDepotIntegration.SyncManagedApp(appId, lua);
                if (synced)
                    Console.WriteLine($"LuaTools registered app {appId} and its native depots with SLSsteam. Restart Steam to load the new download plan.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Console.Error.WriteLine($"LuaTools imported app {appId}, but could not register it in SLSsteam: {ex.Message}");
            }
        }
        try { cache.RecordLoadedAppId(appId); }
        catch { /* the notification is cosmetic */ }
        try { Installed?.Invoke(appId); }
        catch { /* a subscriber blowing up must never fail an install */ }
    }

    // setManifestid(depot, "manifestid", ...). Pins a depot to a fixed version. Commenting it out
    // (and skipping the .manifest) lets Steam fetch the latest, so the app auto-updates.
    [GeneratedRegex(@"^(\s*)(setManifestid\s*\()", RegexOptions.IgnoreCase)]
    private static partial Regex SetManifestLineRegex();

    /// <summary>Comment out every (uncommented) setManifestid line so the app isn't version-pinned.</summary>
    private static string CommentOutManifestPins(string lua)
    {
        var lines = lua.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string trimmed = lines[i].TrimStart();
            if (trimmed.StartsWith("--")) continue; // already commented
            // Preserve the original leading whitespace, insert "-- " before setManifestid.
            lines[i] = SetManifestLineRegex().Replace(lines[i], "$1-- $2");
        }
        return string.Join('\n', lines);
    }

    /// <summary>
    /// Write a lua to <paramref name="dest"/>. Comments out manifest pins when AutoUpdate is on, UNLESS
    /// <paramref name="forceLocked"/> is set (Denuvo fixes must stay version-pinned → keep setManifestid).
    /// </summary>
    private void WriteLua(string sourceLuaPath, string dest, bool forceLocked = false, bool allowOverwrite = true)
    {
        string staging = Path.Combine(Path.GetDirectoryName(dest)!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            // Imported Lua files contain depot decryption keys. The staging
            // filename is unpredictable, but it MUST also have 0600 mode from
            // creation, and never rely on the user's umask.
            if (new FileInfo(sourceLuaPath).Length > 16 * 1024 * 1024)
                throw new InvalidDataException("Lua source exceeds 16 MiB.");
            if (AutoUpdate && !forceLocked)
            {
                using var text = new MemoryStream(
                    System.Text.Encoding.UTF8.GetBytes(
                        CommentOutManifestPins(File.ReadAllText(sourceLuaPath))),
                    writable: false);
                SafeFiles.WriteReplace(text, staging, 16 * 1024 * 1024);
            }
            else SafeFiles.CopyReplace(sourceLuaPath, staging, 16 * 1024 * 1024);
            StampNow(staging);
            File.Move(staging, dest, overwrite: allowOverwrite);
        }
        finally
        {
            try { File.Delete(staging); } catch { /* best effort */ }
        }
    }

    /// <summary>Path of the already-installed &lt;appid&gt;.lua in stplug-in, or null.</summary>
    public string? ReadInstalledLua(long appId)
    {
        string? dir = steam.StPlugInDir;
        if (dir is null) return null;
        string path = Path.Combine(dir, $"{appId}.lua");
        return File.Exists(path) ? path : null;
    }

    /// <summary>Copy a bare &lt;appid&gt;.lua into stplug-in (overwrites). Used for DLC unlocks.
    /// <paramref name="forceLocked"/> keeps manifest pins (for Denuvo fixes). The build id is read from
    /// <paramref name="luaPath"/>'s own name, so a &lt;appid&gt;_&lt;buildid&gt;.lua is vaulted as that build.</summary>
    public InstallResult InstallLua(string luaPath, long appId, bool forceLocked = false, string? source = null, bool allowOverwrite = true) =>
        InstallLua(luaPath, Path.GetFileName(luaPath), appId, forceLocked, source, allowOverwrite);

    internal InstallResult InstallDownloadedLua(DownloadedFile file, long appId, bool forceLocked = false,
        string? source = null, bool allowOverwrite = true) =>
        InstallLua(file.FilePath, file.FileName, appId, forceLocked, source, allowOverwrite);

    private InstallResult InstallLua(string luaPath, string originalName, long appId, bool forceLocked,
        string? source, bool allowOverwrite)
    {
        string? dir = steam.StPlugInDir;
        if (dir is null) return InstallResult.Fail(Resources.Strings.Err_SteamNotFound);

        try
        {
            if (new FileInfo(luaPath).Length > 16 * 1024 * 1024 ||
                LuaFileParser.Parse(luaPath, appId) is not { } parsed ||
                !parsed.Entries.Any(e => e.Id == appId))
                return InstallResult.Fail("Lua file does not declare the requested app ID, or is too large.");
            long? namedId = AppIdFromFileName(originalName);
            if (namedId is not null && namedId != appId)
                return InstallResult.Fail("Lua filename does not match the requested app ID.");
            Directory.CreateDirectory(dir);
            string dest = Path.Combine(dir, $"{appId}.lua");
            string? buildId = BuildIdFromFileName(originalName);

            WriteLua(luaPath, dest, KeepPinsFor(buildId, forceLocked), allowOverwrite);
            CaptureInstalled(appId, dest, buildId, source); // exactly what Steam now reads → the active build
            RecordLoaded(appId);
            return new InstallResult(LuaInstalled: true, ManifestCount: 0, Failed: [], Error: null);
        }
        catch (Exception ex)
        {
            return InstallResult.Fail(ex.Message);
        }
    }

    /// <summary>
    /// Stamp a freshly-installed file's timestamps to "now". File.Copy/extract carries the source's
    /// timestamps (and NTFS tunneling can preserve an old CreationTime when overwriting), so without
    /// this a just-added lua can show a months-old "Added" date. Best-effort.
    /// </summary>
    private static void StampNow(string path)
    {
        try
        {
            var now = DateTime.Now;
            File.SetCreationTime(path, now);
            File.SetLastWriteTime(path, now);
        }
        catch { /* timestamp is cosmetic, never fail an install over it */ }
    }

    /// <summary>
    /// Every installed game lua in stplug-in, as (appid, full path). Skips non-numeric names
    /// (Steamtools.lua etc.). Shared by the Manage and Builds pages so the scan rule lives in one place.
    /// </summary>
    public static IEnumerable<(long AppId, string Path)> EnumerateInstalled(string stPlugInDir)
    {
        if (!Directory.Exists(stPlugInDir)) yield break;
        foreach (string path in Directory.EnumerateFiles(stPlugInDir, "*.lua"))
            if (long.TryParse(Path.GetFileNameWithoutExtension(path), out long appId))
                yield return (appId, path);
    }

    /// <summary>True if the path is a file type we know how to install (.lua, .manifest, .zip).</summary>
    public static bool IsInstallable(string path)
    {
        string ext = Path.GetExtension(path);
        return ext.Equals(".lua", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".manifest", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".zip", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The appid a dropped .lua/.zip represents, taken from the leading digits of its file name.
    /// Tolerates the browser's duplicate suffix and similar, e.g. "3768760 (1).lua" → 3768760.
    /// </summary>
    public static long? AppIdFromFileName(string path)
    {
        string stem = Path.GetFileNameWithoutExtension(path);
        var m = Regex.Match(stem, @"^\s*(\d+)");
        return m.Success && long.TryParse(m.Groups[1].Value, out long id) ? id : null;
    }

    /// <summary>
    /// Resolve the appid for a dropped .zip: the zip's own filename if numeric, else the numeric name
    /// of the .lua entry inside it (e.g. a zip containing 480.lua). Null if neither yields an appid.
    /// </summary>
    public static long? AppIdForZip(string zipPath)
    {
        if (AppIdFromFileName(zipPath) is { } fromName) return fromName;
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            foreach (var entry in archive.Entries)
                // AppIdFromFileName (leading digits) rather than a whole-name parse, so a build-named
                // entry like "386940_18234567.lua" still resolves to 386940.
                if (entry.Name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) &&
                    AppIdFromFileName(entry.Name) is { } id)
                    return id;
        }
        catch { /* unreadable zip. Caller handles null */ }
        return null;
    }

    /// <summary>
    /// Install a loose .lua file by its filename appid (&lt;appid&gt;.lua → stplug-in). The .lua at
    /// <paramref name="luaPath"/> may have any name; it's copied as &lt;appid&gt;.lua.
    /// </summary>
    public InstallResult InstallLuaFile(string luaPath, long appId, bool forceLocked = false, string? source = null) =>
        InstallLua(luaPath, appId, forceLocked, source);

    /// <summary>Copy a loose .manifest into depotcache, keeping its (depot_manifest).manifest name.</summary>
    public InstallResult InstallManifestFile(string manifestPath) =>
        InstallManifestFile(manifestPath, steam.DepotCacheDir);

    internal static InstallResult InstallManifestFile(string manifestPath, string? dir)
    {
        if (dir is null) return InstallResult.Fail(Resources.Strings.Err_SteamNotFound);
        string name = Path.GetFileName(manifestPath);
        string? staged = null;
        try
        {
            if (new FileInfo(manifestPath).Length > 512L * 1024 * 1024)
                return InstallResult.Fail("Manifest exceeds the safe size limit.");
            if (!ValidManifestNameAndContent(manifestPath, name))
                return InstallResult.Fail("Manifest identity does not match its filename.");

            Directory.CreateDirectory(dir);
            string dest = Path.Combine(dir, name);
            if (!ValidManifestNameAndContent(dest, name))
            {
                // Verify the staged bytes, then replace an invalid cache entry in one rename.
                staged = Path.Combine(dir, $".{Guid.NewGuid():N}.tmp");
                SafeFiles.CopyReplace(manifestPath, staged, 512L * 1024 * 1024);
                if (!ValidManifestNameAndContent(staged, name))
                    return InstallResult.Fail("Manifest changed while it was being copied.");
                StampNow(staged);
                File.Move(staged, dest, overwrite: true);
            }
            return new InstallResult(LuaInstalled: false, ManifestCount: 1, Failed: [], Error: null);
        }
        catch (Exception ex)
        {
            return InstallResult.Fail(ex.Message);
        }
        finally
        {
            if (staged is not null)
                try { File.Delete(staged); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// Extract a manifest zip into Steam: the .lua → stplug-in (renamed to &lt;appid&gt;.lua),
    /// every *.manifest → depotcache. Zips may carry no manifests. That's fine. Best-effort.
    /// <paramref name="forceLocked"/> keeps manifest pins (for Denuvo fixes).
    /// </summary>
    public InstallResult InstallZip(string zipPath, long appId, bool forceLocked = false, string? source = null,
        bool allowLuaOverwrite = true)
    {
        string? plugDir = steam.StPlugInDir;
        string? depotDir = steam.DepotCacheDir;
        if (plugDir is null || depotDir is null)
            return InstallResult.Fail(Resources.Strings.Err_SteamNotFound);

        ZipArchive archive;
        try { archive = ZipFile.OpenRead(zipPath); }
        catch (Exception ex) { return InstallResult.Fail(string.Format(Resources.Strings.Err_OpenDownloadFailed, ex.Message)); }

        bool luaInstalled = false;
        int manifestCount = 0;
        var failed = new List<string>();

        using (archive)
        {
            if (archive.Entries.Count > 1000)
                return InstallResult.Fail("Archive contains too many entries.");
            var luaEntries = archive.Entries.Where(e =>
                !string.IsNullOrEmpty(e.Name) && e.Name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (luaEntries.Length > 1)
                return InstallResult.Fail("Archive contains multiple Lua files; no changes made.");
            if (luaEntries.Length == 1)
            {
                if (!allowLuaOverwrite && File.Exists(Path.Combine(plugDir, $"{appId}.lua")))
                    return InstallResult.Fail($"Lua already exists for App ID {appId}.");
                var lua = luaEntries[0];
                if (lua.Length > 16 * 1024 * 1024 ||
                    (AppIdFromFileName(lua.Name) is { } named && named != appId))
                    return InstallResult.Fail("Archive Lua identity does not match the requested app ID.");
                using var reader = new StreamReader(lua.Open());
                string body = reader.ReadToEnd();
                if (!Regex.IsMatch(body, $@"^\s*addappid\s*\(\s*{appId}\s*[,)]",
                        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant))
                    return InstallResult.Fail("Archive Lua does not declare the requested app ID.");
            }
            // Validate every manifest before writing any Lua or manifest to Steam. A bad archive
            // must not leave a partially installed app behind.
            foreach (var entry in archive.Entries.Where(e =>
                !string.IsNullOrEmpty(e.Name) && e.Name.EndsWith(".manifest", StringComparison.OrdinalIgnoreCase)))
            {
                if (entry.Length > 512L * 1024 * 1024)
                    return InstallResult.Fail("Manifest exceeds the safe size limit.");
                string staged = Path.GetTempFileName();
                try
                {
                    using (var src = entry.Open())
                    using (var dst = File.Create(staged)) src.CopyTo(dst);
                    if (!ValidManifestNameAndContent(staged, entry.Name))
                        return InstallResult.Fail("Archive manifest identity does not match its filename.");
                }
                finally { try { File.Delete(staged); } catch { } }
            }
            try { Directory.CreateDirectory(plugDir); } catch { /* reported per-file below */ }
            try { Directory.CreateDirectory(depotDir); } catch { }

            // Install the Lua first so a concurrent import cannot cause a bundle to write
            // manifests after the requested Lua install was refused.
            foreach (var entry in archive.Entries.OrderByDescending(entry =>
                         entry.Name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)))
            {
                if (string.IsNullOrEmpty(entry.Name)) continue; // skip directory entries

                string name = entry.Name;
                bool isLua = name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase);
                bool isManifest = name.EndsWith(".manifest", StringComparison.OrdinalIgnoreCase);
                if (!isLua && !isManifest) continue; // ignore anything else

                // The lua is forced to <appid>.lua; manifests keep their (depot_manifest) name.
                string dest = isLua
                    ? Path.Combine(plugDir, $"{appId}.lua")
                    : Path.Combine(depotDir, name);

                // Avoid replacing a valid cache entry that Steam may already have open.
                if (isManifest && ValidManifestNameAndContent(dest, name))
                {
                    manifestCount++;
                    continue;
                }

                try
                {
                    if (isLua)
                    {
                        // Extract to a temp file, then write the (possibly manifest-stripped) lua.
                        string tmp = Path.Combine(Path.GetTempPath(), $"luatools_{Guid.NewGuid():N}.lua");
                        try
                        {
                            using (var luaStream = entry.Open())
                                SafeFiles.WriteReplace(luaStream, tmp, 16 * 1024 * 1024);
                            // The ENTRY name is what carries the build id ("386940_18234567.lua"); `dest`
                            // has already been flattened to <appid>.lua above, so it can't be read from there.
                            string? buildId = BuildIdFromFileName(name);

                            WriteLua(tmp, dest, KeepPinsFor(buildId, forceLocked), allowLuaOverwrite);
                            CaptureInstalled(appId, dest, buildId, source);
                            luaInstalled = true;
                            RecordLoaded(appId);
                        }
                        finally { try { File.Delete(tmp); } catch { /* best effort */ } }
                    }
                    else
                    {
                        string staging = Path.Combine(depotDir, $".{Guid.NewGuid():N}.tmp");
                        try
                        {
                            using (var manifestStream = entry.Open())
                                SafeFiles.WriteReplace(manifestStream, staging, 512L * 1024 * 1024);
                            if (!ValidManifestNameAndContent(staging, name))
                                throw new InvalidDataException("Archive manifest identity changed.");
                            StampNow(staging);
                            File.Move(staging, dest, overwrite: true);
                            manifestCount++;
                        }
                        finally { try { File.Delete(staging); } catch { /* best effort */ } }
                    }
                }
                catch
                {
                    if (isLua && !allowLuaOverwrite && !luaInstalled)
                        return InstallResult.Fail("Could not install the bundle's Lua. No manifests were written.");
                    failed.Add(name); // e.g. file locked because Steam is running
                }
            }
        }

        return new InstallResult(luaInstalled, manifestCount, failed, Error: null);
    }

    private static bool ValidManifestNameAndContent(string path, string name)
    {
        var match = Regex.Match(name, @"^(\d+)_(\d+)\.manifest$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success && long.TryParse(match.Groups[1].Value, out long depotId) &&
            ManifestFile.Matches(path, depotId, match.Groups[2].Value);
    }
}
