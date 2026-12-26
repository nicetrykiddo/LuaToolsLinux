using System.IO;

namespace LuaToolsGui.Services;

/// <summary>
/// The upstream standalone launcher uses ~/.local/share/SLSsteam/SLSsteam.so
/// while the Arch package upgrades /usr/lib/libSLSsteam.so. SteamRT may not
/// resolve a symlink crossing those mount namespaces, so publish a real file.
/// </summary>
internal static class SlsUserModuleSync
{
    // Returns null when no legacy copy exists, an empty string when it is
    // already current, or the backup path when the module was replaced.
    internal static string? SyncExisting(string packaged, string legacy)
    {
        if (!OperatingSystem.IsLinux()) return null;
        var target = new FileInfo(legacy);
        if (!target.Exists && target.LinkTarget is null) return null;
        if (!File.Exists(packaged))
            throw new FileNotFoundException("The packaged SLSsteam module is missing.", packaged);

        string directory = Path.GetDirectoryName(Path.GetFullPath(legacy))!;
        if (new DirectoryInfo(directory).LinkTarget is not null)
            throw new IOException("Refusing to modify a SLSsteam module inside a symlinked directory.");

        if (target.LinkTarget is null && target.Exists &&
            AssetHash.OfFile(packaged).Equals(AssetHash.OfFile(legacy), StringComparison.OrdinalIgnoreCase))
            return "";

        string staged = Path.Combine(directory, ".SLSsteam." + Guid.NewGuid().ToString("N") + ".tmp");
        string backup = legacy + ".luatools-backup." + DateTime.UtcNow.ToString("yyyyMMddHHmmss") +
            "." + Guid.NewGuid().ToString("N")[..8];
        try
        {
            File.Copy(packaged, staged);
            File.SetUnixFileMode(staged, File.GetUnixFileMode(packaged));
            // Rename rather than overwrite a running Steam module: the old
            // inode stays mapped until the user safely restarts Steam.
            File.Move(legacy, backup);
            try { File.Move(staged, legacy); }
            catch
            {
                File.Move(backup, legacy);
                throw;
            }
            return backup;
        }
        finally { if (File.Exists(staged)) File.Delete(staged); }
    }
}
