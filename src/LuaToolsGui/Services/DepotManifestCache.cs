using System.IO.Compression;

namespace LuaToolsGui.Services;

internal static class DepotManifestCache
{
    internal const long MaxPayloadBytes = 512L * 1024 * 1024;

    internal static async Task<string> FetchAsync(long depot, string manifest, string cache,
        Func<string, CancellationToken, Task<DownloadedFile>> download, CancellationToken ct)
    {
        if (depot is <= 0 or > uint.MaxValue || !ulong.TryParse(manifest, out ulong gid) ||
            gid == 0 || gid.ToString() != manifest)
            throw new InvalidDataException("The depot or manifest ID is invalid.");

        string name = $"{depot}_{gid}.manifest";
        string dest = Path.Combine(cache, name);
        if (ManifestFile.Matches(dest, depot, manifest)) return dest;

        string stage = Directory.CreateTempSubdirectory("luatools-manifest-").FullName;
        try
        {
            var downloaded = await download(stage, ct);
            string payload = downloaded.FilePath;
            if (new FileInfo(payload).Length > MaxPayloadBytes)
                throw new InvalidDataException("The manifest download is too large.");

            if (Downloads.ManifestJobFactory.IsZip(payload))
            {
                using var zip = ZipFile.OpenRead(payload);
                var entries = zip.Entries.Where(entry => entry.Name.Length > 0).Take(2).ToArray();
                if (entries.Length != 1 || entries[0].Length > MaxPayloadBytes)
                    throw new InvalidDataException("The manifest archive must contain one manifest.");
                string extracted = Directory.CreateDirectory(Path.Combine(stage, "unpacked")).FullName;
                payload = Path.Combine(extracted, name);

                await using var input = entries[0].Open();
                await using var output = File.Create(payload);
                var buffer = new byte[81920];
                long written = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, ct)) > 0)
                {
                    if (read > MaxPayloadBytes - written)
                        throw new InvalidDataException("The manifest download is too large.");
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    written += read;
                }
            }

            ct.ThrowIfCancellationRequested();
            if (!HasSteamPayload(payload) || !ManifestFile.Matches(payload, depot, manifest))
                throw new InvalidDataException("The downloaded manifest did not match the requested depot and version.");
            // The API uses our canonical filename and the wrapper path above also uses it.
            var result = LuaInstaller.InstallManifestFile(payload, cache);
            if (result.AnyFailed || !ManifestFile.Matches(dest, depot, manifest))
                throw new IOException(result.Error ?? "The manifest could not be saved to Steam's cache.");
            return dest;
        }
        finally
        {
            try { Directory.Delete(stage, recursive: true); } catch { /* best effort */ }
        }
    }
    private static bool HasSteamPayload(string path)
    {
        using var file = File.OpenRead(path);
        ReadOnlySpan<byte> expected = [0xD0, 0x17, 0xF6, 0x71];
        Span<byte> header = stackalloc byte[4];
        return file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length &&
            header.SequenceEqual(expected);
    }

}
