using System.IO.Compression;
using System.Text.RegularExpressions;

namespace LuaToolsLinux;

internal sealed record ImportReport(string Source, string? AppId, bool LuaInstalled, int Manifests,
    IReadOnlyList<string> Errors, bool ActivationConfirmed = false)
{
    public bool Success => Errors.Count == 0 && (LuaInstalled || Manifests > 0);
}

internal sealed class ArtifactImporter(string steamRoot, bool autoUpdate, BuildStore builds)
{
    private static readonly Regex LuaName = new(
        @"^(?<id>[0-9]+)(?:_(?<build>[0-9]+))?(?: \([0-9]+\))?\.lua$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex ZipName = new(
        @"^(?<id>[0-9]+)(?:_[0-9]+)?(?: \([0-9]+\))?\.zip$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex ManifestName = new(
        @"^[0-9]+_[0-9]+\.manifest$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PinLine = new(
        @"^(\s*)(setManifestid\s*\()", RegexOptions.IgnoreCase | RegexOptions.Multiline);

    private static readonly Regex ActiveApp = new(
        @"^\s*addappid\s*\(\s*(?<id>[0-9]+)(?=\s*[,\)])",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private const long MaxLua = 16L * 1024 * 1024;
    private const long MaxManifest = 512L * 1024 * 1024;

    internal static (string Id, string? Build)? ParseLuaName(string name)
    {
        var m = LuaName.Match(name);
        var id = m.Groups["id"].Value;
        return m.Success && SteamLibrary.IsAppId(id)
            ? (id, m.Groups["build"].Success ? m.Groups["build"].Value : null) : null;
    }

    private string LuaDest(string id) => Path.Combine(steamRoot, "config", "stplug-in", id + ".lua");
    private string ManifestDest(string name) => Path.Combine(steamRoot, "depotcache", name);

    public ImportReport Import(string input, string? expectedId = null, bool forceLocked = false)
    {
        if (!SteamLibrary.IsSteamRoot(steamRoot))
            return new(input, null, false, 0, ["Steam installation directory is unavailable."]);
        if (!File.Exists(input)) return new(input, null, false, 0, ["File is missing."]);
        if (expectedId is not null && !SteamLibrary.IsAppId(expectedId))
            return new(input, null, false, 0, ["Invalid app ID."]);
        try
        {
            var extension = Path.GetExtension(input).ToLowerInvariant();
            if (extension is ".lua")
            {
                var identity = ParseLuaName(Path.GetFileName(input));
                if (expectedId is not null && identity is { } declared && declared.Id != expectedId)
                    return new(input, expectedId, false, 0, ["Lua file app ID does not match the requested game."]);
                var id = expectedId ?? identity?.Id;
                if (id is null) return new(input, null, false, 0, ["Lua filename needs a numeric app ID."]);
                InstallLua(input, id, identity?.Build, forceLocked);
                return new(input, id, true, 0, []);
            }
            if (extension == ".manifest")
            {
                InstallManifest(input, Path.GetFileName(input));
                return new(input, null, false, 1, []);
            }
            if (extension is ".zip")
            {
                using var peek = File.OpenRead(input);
                Span<byte> signature = stackalloc byte[4];
                if (peek.Read(signature) != 4 || signature[0] != 'P' || signature[1] != 'K')
                {
                    var id = expectedId ?? (ZipName.Match(Path.GetFileName(input)) is var match &&
                        match.Success && SteamLibrary.IsAppId(match.Groups["id"].Value) ? match.Groups["id"].Value : null);
                    if (id is null) return new(input, null, false, 0, ["Unable to identify app ID for bare Lua response."]);
                    InstallLua(input, id, null, forceLocked);
                    return new(input, id, true, 0, []);
                }
                return ImportArchive(input, expectedId, forceLocked);
            }
            return new(input, null, false, 0, ["Supported formats: .lua, .manifest and .zip."]);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            AppPaths.Log(ex);
            return new(input, expectedId, false, 0, [ex.Message]);
        }
    }

    private void InstallLua(string file, string id, string? buildId, bool forceLocked)
    {
        if (new FileInfo(file).Length > MaxLua) throw new InvalidDataException("Lua exceeds size limit.");
        var text = File.ReadAllText(file);
        if (!ActiveApp.Matches(text).Any(m => m.Groups["id"].Value == id))
            throw new InvalidDataException("Lua does not declare the requested app ID.");
        var live = LuaDest(id);
        if (File.Exists(live)) builds.Save(id, live, null, "Previous live build");
        if (!autoUpdate || forceLocked || buildId is not null)
            SafeFiles.CopyReplace(file, live, MaxLua);
        else
        {
            string updated = PinLine.Replace(text, m => m.Groups[1].Value + "-- " + m.Groups[2].Value);
            using var data = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(updated));
            SafeFiles.WriteReplace(data, live, MaxLua);
        }
        try { builds.Save(id, live, buildId, Path.GetFileName(file)); }
        catch (Exception ex) { AppPaths.Log(ex); }
    }

    private void InstallManifest(string file, string name)
    {
        if (!ManifestName.IsMatch(name) || !ManifestIdentity.Matches(file, name))
            throw new InvalidDataException("Depot manifest metadata does not match its filename.");
        var target = ManifestDest(name);
        if (File.Exists(target))
        {
            if (ManifestIdentity.Matches(target, name)) return;
            throw new InvalidDataException("Existing depotcache manifest is invalid; refusing to overwrite automatically.");
        }
        SafeFiles.CopyReplace(file, target, MaxManifest);
    }

    private ImportReport ImportArchive(string file, string? expectedId, bool forceLocked)
    {
        using var archive = ZipFile.OpenRead(file);
        var entries = archive.Entries.Where(e => !string.IsNullOrWhiteSpace(e.Name) &&
            (e.Name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) ||
             e.Name.EndsWith(".manifest", StringComparison.OrdinalIgnoreCase))).ToArray();
        if (entries.Length > 1000) throw new InvalidDataException("Archive contains too many artifacts.");
        var luaEntries = entries.Where(e => e.Name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)).ToArray();
        var distinct = luaEntries.Select(e => ParseLuaName(e.Name)?.Id).Where(id => id is not null).Distinct().ToArray();
        var m = ZipName.Match(Path.GetFileName(file));
        var fileId = m.Success && SteamLibrary.IsAppId(m.Groups["id"].Value) ? m.Groups["id"].Value : null;
        if (expectedId is not null && distinct.Any(app => app != expectedId))
            return new(file, expectedId, false, 0, ["Archive Lua app ID does not match the requested game."]);
        if (expectedId is not null && fileId is not null && fileId != expectedId)
            return new(file, expectedId, false, 0, ["Archive filename app ID does not match the requested game."]);
        string? id = expectedId ?? fileId ?? (distinct.Length == 1 ? distinct[0] : null);
        var errors = new List<string>();
        if (luaEntries.Length > 1 && id is not null && luaEntries.Count(e => ParseLuaName(e.Name)?.Id == id) > 1)
            return new(file, id, false, 0, ["Archive contains multiple Lua files for the same game."]);
        if (distinct.Length > 1) return new(file, id, false, 0, ["Archive contains Lua files for multiple apps."]);
        if (id is null && luaEntries.Length > 0) return new(file, null, false, 0, ["No valid app ID found in archive."]);
        bool installed = false;
        int manifestCount = 0;
        foreach (var entry in entries)
        {
            var isLua = entry.Name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase);
            if (entry.Length > (isLua ? MaxLua : MaxManifest))
            {
                errors.Add(entry.FullName + ": exceeds size limit");
                continue;
            }
            if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
            {
                errors.Add(entry.FullName + ": symlink skipped");
                continue;
            }
            if (!isLua && !ManifestName.IsMatch(entry.Name))
            {
                errors.Add(entry.FullName + ": invalid manifest filename");
                continue;
            }
            var tmp = Path.Combine(Path.GetTempPath(), "luatools-" + Guid.NewGuid().ToString("N") +
                (isLua ? ".lua" : ".manifest"));
            try
            {
                using (var source = entry.Open()) SafeFiles.WriteReplace(source, tmp, isLua ? MaxLua : MaxManifest);
                if (isLua)
                {
                    var parsed = ParseLuaName(entry.Name);
                    if (parsed is not null && parsed.Value.Id != id)
                    {
                        errors.Add(entry.FullName + ": unexpected app ID");
                        continue;
                    }
                    InstallLua(tmp, id!, parsed?.Build, forceLocked);
                    installed = true;
                }
                else
                {
                    InstallManifest(tmp, entry.Name);
                    manifestCount++;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                AppPaths.Log(ex);
                errors.Add(entry.FullName + ": " + ex.Message);
            }
            finally { try { File.Delete(tmp); } catch (IOException ex) { AppPaths.Log(ex); } }
        }
        if (!installed && manifestCount == 0 && errors.Count == 0) errors.Add("Archive contains no supported artifacts.");
        return new(file, id, installed, manifestCount, errors);
    }
}
