using System.IO;
using System.Text.Json;
using DownloadHistoryRecord = LuaToolsGui.Services.Downloads.DownloadHistoryRecord;

namespace LuaToolsGui.Services;

/// <summary>App-tracked bookkeeping (not user settings). Install fingerprints, cached digests, etc.</summary>
public class CacheData
{
    // ── OpenSteamTools install fingerprint (Mode page up-to-date check) ──
    public string? OpenSteamToolsInstalledVersion { get; set; }
    public string? OpenSteamToolsInstalledZipDigest { get; set; }

    // ── Steam appdetails rate-limit window (rolling ~200 req / ~200s per IP) ──
    // Unix-ms timestamps of recent requests, so the sliding window survives restarts and we don't
    // burst fresh into a still-counting window.
    public List<long> SteamApiRequestTimes { get; set; } = [];

    // ── Donate Keys dedup (permanent) ────────────────────────────────
    // Appids whose decryption keys have already been donated. The backend accepts each depot only
    // once per IP, so this is permanent. A donated appid is never re-sent.
    public List<string> DonatedAppIds { get; set; } = [];

    // ── Hardware appid blacklist (refreshed from GitHub, ~14-day TTL) ──
    // Steam "hardware" appids (Deck, Index, controllers, VR) to hide from featured/search.
    public List<long> HardwareAppIds { get; set; } = [];
    public long HardwareAppIdsFetchedAtMs { get; set; } // Unix-ms of last successful fetch; 0 = never

    // ── Loaded-apps notification list (dismissable) ──────────────────
    // Appids the plugin surfaces as "recently loaded" on the store page; cleared on dismiss.
    // Replaces the old Lua backend's loadedappids.txt.
    public List<long> LoadedAppIds { get; set; } = [];

    // ── First-run onboarding ─────────────────────────────────────────
    // True once the user has seen (and dismissed) the welcome overlay, or the app decided they're
    // already set up. Kept in cache (not settings). It's app bookkeeping, not a user preference.
    public bool OnboardingComplete { get; set; }

    // ── Downloads tab history ────────────────────────────────────────
    // Finished downloads shown in the Downloads tab, newest first, capped. Records only: a queued job
    // holds delegates and can't be serialized, so nothing here is resumable.
    public List<Downloads.DownloadHistoryRecord> DownloadHistory { get; set; } = [];

    // ── Downloaded tool fingerprints (DepotDownloader, Steamless, SteamAutoCrack) ──
    // The release tag last installed, plus when we last asked GitHub. Without these the tools were
    // fetched once by a bare File.Exists check and then pinned forever, which matters now that the
    // DepotDownloader re-pack republishes on every upstream release. CheckedAtMs is Unix-ms; 0 = never.
    public string? DepotDownloaderVersion { get; set; }
    public long DepotDownloaderCheckedAtMs { get; set; }
    public string? SteamlessVersion { get; set; }
    public long SteamlessCheckedAtMs { get; set; }
    public string? SteamAutoCrackVersion { get; set; }
    public long SteamAutoCrackCheckedAtMs { get; set; }
}

/// <summary>
/// Persists internal app state to %AppData%\LuaToolsGui\cache.json. Distinct from user-facing
/// settings (SettingsService). Use this for values the app records about itself (versions/hashes
/// of installed components, cached lookups), not for choices the user makes.
/// </summary>
public class CacheService
{
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly string _directory;
    private readonly string _filePath;

    public CacheService() : this(AppPaths.ConfigRoot) { }

    internal CacheService(string configRoot)
    {
        _directory = Path.Combine(configRoot, "LuaToolsGui");
        _filePath = Path.Combine(_directory, "cache.json");
    }

    public string? OpenSteamToolsInstalledVersion
    {
        get => Read().OpenSteamToolsInstalledVersion;
        set => Update(cache => cache.OpenSteamToolsInstalledVersion = string.IsNullOrWhiteSpace(value) ? null : value);
    }

    public string? OpenSteamToolsInstalledZipDigest
    {
        get => Read().OpenSteamToolsInstalledZipDigest;
        set => Update(cache => cache.OpenSteamToolsInstalledZipDigest = string.IsNullOrWhiteSpace(value) ? null : value);
    }

    public IReadOnlyList<long> GetSteamApiRequestTimes() => Read().SteamApiRequestTimes;

    public void SaveSteamApiRequestTimes(IEnumerable<long> times) =>
        Update(cache => cache.SteamApiRequestTimes = times.ToList());

    public IReadOnlyCollection<string> GetDonatedAppIds() => Read().DonatedAppIds;

    public void SaveDonatedAppIds(IEnumerable<string> appIds) =>
        Update(cache => cache.DonatedAppIds = cache.DonatedAppIds.Union(appIds).ToList());

    public IReadOnlyList<long> GetHardwareAppIds() => Read().HardwareAppIds;

    public long GetHardwareAppIdsFetchedAt() => Read().HardwareAppIdsFetchedAtMs;

    public void SaveHardwareAppIds(IEnumerable<long> ids, long fetchedAtMs) => Update(cache =>
    {
        if (fetchedAtMs < cache.HardwareAppIdsFetchedAtMs) return;
        cache.HardwareAppIds = ids.Distinct().ToList();
        cache.HardwareAppIdsFetchedAtMs = fetchedAtMs;
    });

    public IReadOnlyList<long> GetLoadedAppIds() => Read().LoadedAppIds;

    public void RecordLoadedAppId(long id) => Update(cache =>
    {
        if (!cache.LoadedAppIds.Contains(id)) cache.LoadedAppIds.Add(id);
    });

    public void ClearLoadedAppIds() => Update(cache => cache.LoadedAppIds.Clear());

    public void RemoveLoadedAppId(long id) => Update(cache => cache.LoadedAppIds.Remove(id));

    public IReadOnlyList<DownloadHistoryRecord> GetDownloadHistory() => Read().DownloadHistory;

    public void RecordDownloadHistory(IEnumerable<DownloadHistoryRecord> records) => Update(cache =>
        cache.DownloadHistory = records.Concat(cache.DownloadHistory)
            .DistinctBy(record => record.Id)
            .OrderByDescending(record => record.CompletedAtMs)
            .Take(100)
            .ToList());

    public void MarkDepotHistoryImported(string id, string destination) => Update(cache =>
    {
        int index = cache.DownloadHistory.FindIndex(record => record.Id == id);
        if (index >= 0)
            cache.DownloadHistory[index] = cache.DownloadHistory[index] with
            {
                RevealPath = destination,
                Message = "Downloaded files placed in Steam's game folder. Steam still needs to validate them."
            };
    });

    /// <summary>Persist an overlay handoff outcome without changing completed download files.</summary>
    public void RecordDepotHandoffMessage(string id, long appId, string message) => Update(cache =>
    {
        int index = cache.DownloadHistory.FindIndex(record => record.Id == id &&
            record.AppId == appId && record.Kind == nameof(Downloads.DownloadKind.Depot));
        if (index >= 0)
            cache.DownloadHistory[index] = cache.DownloadHistory[index] with { Message = message };
    });

    public void ClearDownloadHistory() => Update(cache => cache.DownloadHistory.Clear());

    public void RemoveDownloadHistory(string id) =>
        Update(cache => cache.DownloadHistory.RemoveAll(record => record.Id == id));

    public string? DepotDownloaderVersion
    {
        get => Read().DepotDownloaderVersion;
        set => Update(cache => cache.DepotDownloaderVersion = value);
    }

    public long DepotDownloaderCheckedAtMs
    {
        get => Read().DepotDownloaderCheckedAtMs;
        set => Update(cache => cache.DepotDownloaderCheckedAtMs = value);
    }

    public string? SteamlessVersion
    {
        get => Read().SteamlessVersion;
        set => Update(cache => cache.SteamlessVersion = value);
    }

    public long SteamlessCheckedAtMs
    {
        get => Read().SteamlessCheckedAtMs;
        set => Update(cache => cache.SteamlessCheckedAtMs = value);
    }

    public string? SteamAutoCrackVersion
    {
        get => Read().SteamAutoCrackVersion;
        set => Update(cache => cache.SteamAutoCrackVersion = value);
    }

    public long SteamAutoCrackCheckedAtMs
    {
        get => Read().SteamAutoCrackCheckedAtMs;
        set => Update(cache => cache.SteamAutoCrackCheckedAtMs = value);
    }

    public bool OnboardingComplete
    {
        get => Read().OnboardingComplete;
        set => Update(cache => cache.OnboardingComplete = value);
    }

    private CacheData Read()
    {
        try { return ReadCurrent(); }
        catch (IOException) { return new CacheData(); }
        catch (UnauthorizedAccessException) { return new CacheData(); }
        catch (JsonException) { return new CacheData(); }
    }

    private CacheData ReadCurrent()
    {
        try
        {
            return JsonSerializer.Deserialize<CacheData>(File.ReadAllText(_filePath)) ?? new CacheData();
        }
        catch (FileNotFoundException) { return new CacheData(); }
        catch (DirectoryNotFoundException) { return new CacheData(); }
    }

    private void Update(Action<CacheData> change)
    {
        Directory.CreateDirectory(_directory);
        using var gate = JsonFileWriteGate.Open(_filePath);
        CacheData cache;
        try { cache = ReadCurrent(); }
        catch (JsonException)
        {
            File.Move(_filePath, _filePath + ".corrupt", overwrite: true);
            cache = new CacheData();
        }
        change(cache);

        // Multiple desktop/overlay processes may share this cache. The write
        // gate serializes them; a unique private stage avoids predictable
        // symlink targets and half-written final JSON after a crash.
        string temporaryPath = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.Write,
                Share = FileShare.None
            };
            if (OperatingSystem.IsLinux())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var output = new FileStream(temporaryPath, options))
            using (var writer = new StreamWriter(output))
            {
                writer.Write(JsonSerializer.Serialize(cache, WriteOptions));
                writer.Flush();
                output.Flush(flushToDisk: true);
            }
            File.Move(temporaryPath, _filePath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
            catch (IOException) { }
        }
    }
}
