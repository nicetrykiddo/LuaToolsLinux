namespace LuaToolsLinux;

internal sealed record DepotEntry(string Id, string Manifest, ulong Size);
internal sealed record InstalledGame(string AppId, string Name, string LibraryPath,
    string? InstallPath, string BuildId, ulong Size, ulong Downloaded, ulong DownloadTotal,
    ulong StateFlags, IReadOnlyList<DepotEntry> Depots)
{
    public bool IsInstalled => InstallPath is not null && Directory.Exists(InstallPath);
    public bool HasPendingDownload => DownloadTotal > Downloaded;
}
internal sealed record LibrarySnapshot(IReadOnlyList<InstalledGame> Games, IReadOnlyList<string> Warnings);

internal static class SteamLibrary
{
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static bool IsSteamRoot(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Directory.Exists(path) &&
        File.Exists(Path.Combine(path, "steam.sh")) &&
        Directory.Exists(Path.Combine(path, "steamapps"));

    public static string? Discover()
    {
        var data = AppPaths.DataRoot;
        string[] candidates =
        {
            Path.Combine(data, "Steam"), Path.Combine(Home, ".steam", "root"),
            Path.Combine(Home, ".steam", "steam"),
            Path.Combine(Home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"),
            Path.Combine(Home, ".var", "app", "com.valvesoftware.Steam", "data", "Steam")
        };
        return candidates.FirstOrDefault(IsSteamRoot);
    }

    private static bool ReadError(Exception ex) => ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException;
    private static ulong Number(string? value) => ulong.TryParse(value, out var n) ? n : 0;
    private static Vdf Read(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length > 32 * 1024 * 1024) throw new FormatException("Metadata file exceeds 32 MiB.");
                using var reader = new StreamReader(stream);
                return Vdf.Parse(reader.ReadToEnd());
            }
            catch (Exception ex) when (attempt < 2 && (ex is IOException or FormatException))
            {
                Thread.Sleep(40 * (attempt + 1));
            }
        }
    }

    public static string? ResolveRoot(string? configured) =>
        IsSteamRoot(configured) ? configured : Discover();

    public static bool IsAppId(string? value) =>
        !string.IsNullOrEmpty(value) && value.All(char.IsAsciiDigit) && uint.TryParse(value, out uint id) && id > 0;

    public static LibrarySnapshot ReadInstalled(string root)
    {
        var warnings = new List<string>();
        var games = new List<InstalledGame>();
        var libraries = new HashSet<string>(StringComparer.Ordinal) { Path.GetFullPath(root) };
        var index = Path.Combine(root, "steamapps", "libraryfolders.vdf");
        if (File.Exists(index))
        {
            try
            {
                var folders = Read(index).Get("libraryfolders");
                if (folders is not null)
                    foreach (var (key, value) in folders.Entries)
                    {
                        if (!uint.TryParse(key, out _)) continue;
                        string? path = value.Text("path") ?? value.Value;
                        if (!string.IsNullOrEmpty(path) && Path.IsPathRooted(path))
                            libraries.Add(Path.GetFullPath(path));
                    }
            }
            catch (Exception ex) when (ReadError(ex)) { warnings.Add($"Cannot read libraryfolders.vdf: {ex.Message}"); }
        }

        foreach (var library in libraries)
        {
            var steamapps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(steamapps))
            {
                warnings.Add($"Library unavailable: {library}");
                continue;
            }

            try
            {
                foreach (var manifest in Directory.EnumerateFiles(steamapps, "appmanifest_*.acf"))
                {
                    try
                    {
                        var app = Read(manifest).Get("AppState");
                        string? id = app?.Text("appid");
                        string? name = app?.Text("name");
                        if (!IsAppId(id) || string.IsNullOrWhiteSpace(name) ||
                            Path.GetFileName(manifest) != $"appmanifest_{id}.acf")
                            continue;
                        string? install = app!.Text("installdir");
                        string? installPath = null;
                        if (!string.IsNullOrWhiteSpace(install) && install is not ("." or "..") &&
                            install == Path.GetFileName(install) && !Path.IsPathRooted(install))
                            installPath = Path.Combine(steamapps, "common", install);

                        var depots = new List<DepotEntry>();
                        if (app.Get("InstalledDepots") is { } installedDepots)
                            foreach (var (depotId, value) in installedDepots.Entries)
                                if (IsAppId(depotId))
                                    depots.Add(new(depotId, value.Text("manifest") ?? "Unknown", Number(value.Text("size"))));

                        games.Add(new(id!, name!, library, installPath, app.Text("buildid") ?? "Unknown",
                            Number(app.Text("SizeOnDisk")), Number(app.Text("BytesDownloaded")),
                            Number(app.Text("BytesToDownload")), Number(app.Text("StateFlags")), depots));
                    }
                    catch (Exception ex) when (ReadError(ex)) { warnings.Add($"Cannot read {Path.GetFileName(manifest)}: {ex.Message}"); }
                }
            }
            catch (Exception ex) when (ReadError(ex)) { warnings.Add($"Cannot list {steamapps}: {ex.Message}"); }
        }

        return new LibrarySnapshot(games.GroupBy(g => g.AppId).Select(g => g.OrderByDescending(x => x.IsInstalled).First())
            .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToArray(), warnings);
    }
}
