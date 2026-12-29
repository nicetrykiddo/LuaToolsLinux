namespace LuaToolsGui.Services;

internal static class SafeFiles
{
    public static void CopyReplace(string from, string destination, long maxBytes)
    {
        using var src = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (src.Length > maxBytes) throw new InvalidDataException("Artifact exceeds the size limit.");
        WriteReplace(src, destination, maxBytes);
    }

    public static void WriteReplace(Stream from, string destination, long maxBytes)
    {
        var parent = Path.GetDirectoryName(destination) ?? throw new ArgumentException("Missing destination directory.");
        Directory.CreateDirectory(parent);
        var tmp = Path.Combine(parent, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var dest = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buf = new byte[128 * 1024];
                long total = 0;
                while (true)
                {
                    int read = from.Read(buf);
                    if (read == 0) break;
                    total += read;
                    if (total > maxBytes) throw new InvalidDataException("Artifact exceeds the size limit.");
                    dest.Write(buf, 0, read);
                }
                dest.Flush(flushToDisk: true);
            }
            // Lua sources contain depot keys. Respect no broader permissions
            // than owner read/write regardless of the user's umask.
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(tmp, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
