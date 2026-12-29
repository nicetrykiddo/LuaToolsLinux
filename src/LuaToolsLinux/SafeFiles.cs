namespace LuaToolsLinux;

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
            // This legacy frontend also imports depot-key Lua files. Create
            // the stage private BEFORE writing any content to disk.
            using (var dest = new FileStream(tmp, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            }))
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
            File.Move(tmp, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
