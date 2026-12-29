using System.IO;
using System.Net.Http;

namespace LuaToolsGui.Services.Downloads;

/// <summary>
/// The shared response→file copy loop for manifest and Denuvo-fix downloads, plus the interim staging
/// folder they land in.
/// </summary>
/// <remarks>
/// This body previously existed twice, byte for byte: <c>LuaToolsApiClient.SaveResponseAsync</c> and
/// <c>HubcapService.SaveResponseAsync</c>, each with its own private copy of the staging path constant.
/// Both now delegate here, so the progress contract and the filename sanitising live in one place.
///
/// Staging is under %TEMP% so downloads never pollute the user's Downloads folder. Files are deleted by
/// the caller once installed; <see cref="SweepStale"/> catches whatever a crash or a declined overwrite
/// confirmation left behind.
/// </remarks>
internal static class HttpFileDownloader
{
    /// <summary>Interim staging destination. Downloads land here, then are deleted once installed.</summary>
    public static readonly string StagingFolder =
        Path.Combine(Path.GetTempPath(), "LuaToolsGui", "downloads");

    /// <summary>Stream the response body to a staged file, reporting byte counts as it goes.</summary>
    public static async Task<DownloadedFile> SaveResponseAsync(
        HttpResponseMessage res, string fallbackName,
        IProgress<DownloadProgress>? progress, CancellationToken ct,
        string? stagingDirectory = null, long maxBytes = long.MaxValue)
    {
        // Shared staging needs distinct paths even if two apps return "manifest.zip".
        // Dedicated depot-manifest caches require the original final basename, so publish
        // their finished bytes with an atomic rename instead of writing over a live cache.
        string raw = stagingDirectory is null
            ? res.Content.Headers.ContentDisposition?.FileName?.Trim('"') ?? fallbackName
            : fallbackName;
        string fileName = SafeName(raw, fallbackName);

        string directory = stagingDirectory ?? StagingFolder;
        if (stagingDirectory is null && OperatingSystem.IsLinux())
        {
            // Shared /tmp is writable by other users. Avoid following
            // preexisting attacker-controlled symlinks into our staging path.
            DepotDownloaderService.EnsurePrivateStagingDirectory(
                Path.GetDirectoryName(StagingFolder)!);
            DepotDownloaderService.EnsurePrivateStagingDirectory(StagingFolder);
        }
        else Directory.CreateDirectory(directory);
        string id = Guid.NewGuid().ToString("N");
        string filePath = Path.Combine(directory,
            stagingDirectory is null ? id + "-" + fileName : fileName);
        string temporary = Path.Combine(directory, "." + id + ".part");

        long? total = res.Content.Headers.ContentLength;
        if (total > maxBytes) throw new InvalidDataException("The manifest download is too large.");
        try
        {
            await using (var src = await res.Content.ReadAsStreamAsync(ct))
            await using (var dst = new FileStream(temporary, new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            }))
            {
                var buffer = new byte[81920];
                long written = 0;
                int read;
                while ((read = await src.ReadAsync(buffer, ct)) > 0)
                {
                    if (read > maxBytes - written)
                        throw new InvalidDataException("The manifest download is too large.");
                    await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                    written += read;
                    progress?.Report(new DownloadProgress(written, total));
                }
                await dst.FlushAsync(ct);
                progress?.Report(new DownloadProgress(written, total ?? written));
            }
            File.Move(temporary, filePath, overwrite: stagingDirectory is not null);
            return new DownloadedFile(filePath, fileName);
        }
        finally
        {
            try { File.Delete(temporary); } catch (IOException) { }
        }
    }

    internal static string SafeName(string? name, string fallback)
    {
        name = string.IsNullOrWhiteSpace(name) ? fallback : name;
        char[] characters = name.Select(c =>
            c is '/' or '\\' or ':' or '\0' or '\r' or '\n' || char.IsControl(c)
                ? '_' : c).ToArray();
        string cleaned = new string(characters).Trim();
        if (cleaned.Length > 180) cleaned = cleaned[^180..];
        if (cleaned is "" or "." or "..") cleaned = "download.bin";
        foreach (char c in Path.GetInvalidFileNameChars()) cleaned = cleaned.Replace(c, '_');
        return cleaned;
    }

    /// <summary>
    /// Best-effort delete of staged files older than a day. Called once at startup: a download that was
    /// interrupted by a crash, or whose overwrite confirmation was never answered, leaves its zip behind.
    /// </summary>
    public static void SweepStale()
    {
        try
        {
            if (!Directory.Exists(StagingFolder)) return;
            var cutoff = DateTime.UtcNow.AddDays(-1);
            foreach (string path in Directory.EnumerateFiles(StagingFolder))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(path) < cutoff) File.Delete(path);
                }
                catch { /* in use or gone. Next startup gets it */ }
            }
        }
        catch { /* best effort */ }
    }
}
