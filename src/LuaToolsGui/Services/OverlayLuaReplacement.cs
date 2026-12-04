using System.IO.Compression;

namespace LuaToolsGui.Services;

/// <summary>Prepares one Lua replacement for review in a Steam Store tab.</summary>
internal static class OverlayLuaReplacement
{
    private const int MaxLuaBytes = 16 * 1024 * 1024;
    private const long MaxBundleBytes = 512L * 1024 * 1024;

    internal sealed record Review(long AppId, long[] Added, long[] Removed, long[] ChangedPins);
    internal sealed record Pending(string Source, string SourceHash, string Installed, string InstalledHash,
        DateTimeOffset ExpiresAt, Review Preview, bool IsBundle);

    internal static Pending? Prepare(string source, string installed, long appId, bool autoUpdate, out bool manifestOnly)
    {
        bool isBundle = Path.GetExtension(source).Equals(".zip", StringComparison.OrdinalIgnoreCase);
        manifestOnly = false;
        if (new FileInfo(source).Length > (isBundle ? MaxBundleBytes : MaxLuaBytes) ||
            new FileInfo(installed).Length > MaxLuaBytes)
            return null;
        string sourceHash = LuaVault.HashFile(source);
        string installedHash = LuaVault.HashFile(installed);
        var before = LuaFileParser.Parse(installed, appId);
        string? entryName = null;
        LuaContents? after;
        if (isBundle)
        {
            (after, entryName) = ReadBundleLua(source, appId);
            if (entryName is null)
            {
                manifestOnly = true;
                return null;
            }
        }
        else after = LuaFileParser.Parse(source, appId);
        if (before is null || after is null || !after.Entries.Any(entry => entry.Id == appId) ||
            sourceHash != LuaVault.HashFile(source) || installedHash != LuaVault.HashFile(installed))
            return null;

        var changes = LuaFileParser.Diff(before, after);
        var activePins = autoUpdate && LuaInstaller.BuildIdFromFileName(entryName ?? source) is null
            ? new Dictionary<long, string>() : after.ActivePins;
        var changedPins = before.ActivePins.Keys.Union(activePins.Keys)
            .Where(id => before.ActivePins.GetValueOrDefault(id) != activePins.GetValueOrDefault(id))
            .Order().ToArray();
        return new Pending(source, sourceHash, installed, installedHash, DateTimeOffset.UtcNow.AddMinutes(5),
            new Review(appId, changes.Added.Select(entry => entry.Id).ToArray(),
                changes.Removed.Select(entry => entry.Id).ToArray(), changedPins), isBundle);
    }

    private static (LuaContents?, string?) ReadBundleLua(string path, long appId)
    {
        using var archive = ZipFile.OpenRead(path);
        if (archive.Entries.Count > 1000)
            throw new InvalidDataException("Bundle has too many entries.");
        var lua = archive.Entries.Where(entry =>
            entry.Name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (lua.Length == 0) return (null, null);
        if (lua.Length != 1 || lua[0].Length > MaxLuaBytes ||
            (LuaInstaller.AppIdFromFileName(lua[0].Name) is long embeddedId && embeddedId != appId))
            throw new InvalidDataException("Bundle Lua has an invalid App ID or size.");

        string scratch = Directory.CreateTempSubdirectory("luatools-review-").FullName;
        try
        {
            string file = Path.Combine(scratch, "incoming.lua");
            lua[0].ExtractToFile(file);
            return (LuaFileParser.Parse(file, appId), lua[0].Name);
        }
        finally
        {
            try { Directory.Delete(scratch, recursive: true); } catch { /* best effort */ }
        }
    }

    internal static string Apply(Pending pending, LuaInstaller installer, string backupRoot)
    {
        long appId = pending.Preview.AppId;
        if (DateTimeOffset.UtcNow > pending.ExpiresAt)
            return "Review expired. Select the Lua file again.";
        if (installer.ReadInstalledLua(appId) != pending.Installed)
            return "The installed Lua changed. Select the replacement again.";

        string? scratch = null;
        try
        {
            if (new FileInfo(pending.Source).Length > (pending.IsBundle ? MaxBundleBytes : MaxLuaBytes) ||
                new FileInfo(pending.Installed).Length > MaxLuaBytes)
                return "One of the Lua files changed. Select it again.";
            scratch = Directory.CreateTempSubdirectory("luatools-lua-").FullName;
            string incoming = Path.Combine(scratch, Path.GetFileName(pending.Source));
            File.Copy(pending.Source, incoming);
            byte[] installedBytes = File.ReadAllBytes(pending.Installed);
            string installedHash = Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(installedBytes));
            if (!string.Equals(installedHash, pending.InstalledHash, StringComparison.OrdinalIgnoreCase) ||
                LuaVault.HashFile(incoming) != pending.SourceHash)
                return "One of the Lua files changed. Select it again.";

            string directory = Path.Combine(backupRoot, appId.ToString());
            Directory.CreateDirectory(directory);
            string backup = Path.Combine(directory, pending.InstalledHash + ".lua");
            if (!File.Exists(backup)) SaveBackup(backup, installedBytes);
            if (LuaVault.HashFile(backup) != pending.InstalledHash)
                return "Could not verify the backup. The installed Lua was kept.";
            if (LuaVault.HashFile(pending.Installed) != pending.InstalledHash)
                return "The installed Lua changed. Select the replacement again.";

            var result = pending.IsBundle
                ? installer.InstallZip(incoming, appId, source: "Steam overlay")
                : installer.InstallLua(incoming, appId, source: "Steam overlay");
            if (pending.IsBundle)
                return result.LuaInstalled
                    ? result.AnyFailed
                        ? $"Bundle partially imported for App ID {appId}. Backup saved."
                        : $"Bundle imported for App ID {appId}. Backup saved."
                    : "Could not replace the Lua from this bundle. Check the manifest IDs and Steam folder permissions.";
            return result.LuaInstalled
                ? result.AnyFailed
                    ? $"Lua replaced for App ID {appId}. Backup saved. Check Steam integration in Settings."
                    : $"Lua replaced for App ID {appId}. Backup saved."
                : "Could not replace the installed Lua.";
        }
        catch (InvalidDataException) { return "Could not read the ZIP bundle."; }
        catch (IOException) { return "Could not read or back up the selected files."; }
        catch (UnauthorizedAccessException) { return "Could not access the Lua files or backup folder."; }
        finally
        {
            if (scratch is not null)
                try { Directory.Delete(scratch, recursive: true); } catch { /* best effort */ }
        }
    }
    private static void SaveBackup(string path, byte[] bytes)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (OperatingSystem.IsLinux())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        try
        {
            using (var stream = new FileStream(temporary, options)) stream.Write(bytes);
            File.Move(temporary, path, overwrite: false);
        }
        finally
        {
            try { File.Delete(temporary); } catch { /* best effort */ }
        }
    }

}
