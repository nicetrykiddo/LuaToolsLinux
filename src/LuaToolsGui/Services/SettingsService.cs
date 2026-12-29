using System.IO;
using System.Text.Json;

namespace LuaToolsGui.Services;

public class AppSettings
{
    public string? SteamPathOverride { get; set; }

    // ── Unlocker mode (Mode page). User's chosen backend ────────────
    // "Ost" | "Bst" | "Custom". Older builds wrote "SteamTools" | "OpenSteamTools" |
    // "OpenSteamToolsNightly" | "CloudRedirect"; see ModeMigration, which rewrites those on startup.
    public string? SelectedMode { get; set; }

    // ── Install behavior ─────────────────────────────────────────────
    // When true (default), installs comment out setManifestid() lines and skip copying .manifest
    // files, so games aren't pinned to a version and Steam keeps them updated. Nullable so we can
    // tell "never set" (→ default ON) from an explicit user choice.
    public bool? AutoUpdateApps { get; set; }

    // Steam depot key sharing is explicit opt-in (default OFF). Historically
    // missing settings enabled it, which was unsafe with the HTTP endpoint.
    public bool? DonateKeys { get; set; }

    // Explicit consent for app-launch usage analytics. Off by default.
    public bool? AnonymousTelemetry { get; set; }

    // Manage-page results-per-page. 0 = "All" (single infinite scroll). Nullable so "never set"
    // (→ default 24) is distinguishable from an explicit choice.
    public int? ManagePageSize { get; set; }

    // Fixes-page results-per-page. 0 = "All" (single infinite scroll). Nullable so "never set"
    // (→ default 24) is distinguishable from an explicit choice.
    public int? FixesPageSize { get; set; }

    // Builds-page game-list results-per-page. 0 = "All". Kept separate from ManagePageSize. The Builds
    // list is a narrow sidebar, so a size that suits the Manage grid rarely suits both.
    public int? BuildsPageSize { get; set; }

    // UI language as a BCP-47 tag ("en", "zh-Hans"). Null = follow the Windows display language.
    public string? Language { get; set; }

    // The user's own Hubcap (hubcapmanifest.com) API key ("smm_…"). Null = not configured; key-gated
    // sources stay locked until set. Stored locally. The app calls Hubcap directly with it.
    public string? HubcapApiKey { get; set; }

    // When true, register the app to launch on Windows sign-in (HKCU …\Run). Nullable so "never set"
    // (→ default OFF) is distinguishable from an explicit choice.
    public bool? StartWithWindows { get; set; }

    // When true, minimizing hides the window to the system tray instead of the taskbar. Nullable so
    // "never set" (→ default OFF) is distinguishable from an explicit choice.
    public bool? MinimizeToTray { get; set; }

    // When true, FastFetch auto-picks the first available source and downloads immediately.
    // Nullable so "never set" (→ default OFF) is distinguishable from an explicit choice.
    public bool? FastFetch { get; set; }

    // How host names are resolved: "Auto" (default), "Always" or "Never". Stored in English because
    // it is matched in code; the Settings page localizes the display only. Null = never set → "Auto".
    // See AppHttp for what each mode does.
    public string? DnsMode { get; set; }

    // Application release channel (distinct from game's manifest auto-update policy).
    public string? UpdateChannel { get; set; }

    // Automatic application release updates; distinct from per-game Lua manifest updates.
    // Null preserves existing startup update behavior (enabled) until the user opts out.
    public bool? AutomaticApplicationUpdates { get; set; }
}

public class SettingsService
{
    private readonly string _dir;
    private readonly string _filePath;

    private AppSettings _settings = new();

    public SettingsService() : this(AppPaths.ConfigRoot) { }

    internal SettingsService(string configRoot, bool preserveCorrupt = true)
    {
        _dir = Path.Combine(configRoot, "LuaToolsGui");
        _filePath = Path.Combine(_dir, "settings.json");
        RestrictExistingSettingsPermissions();
        Load(preserveCorrupt);
    }

    private void RestrictExistingSettingsPermissions()
    {
        if (!OperatingSystem.IsLinux()) return;
        foreach (string path in new[] { _filePath, _filePath + ".bak", _filePath + ".corrupt" })
        {
            try
            {
                if (File.Exists(path) && new FileInfo(path).LinkTarget is null)
                    File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine("Could not protect saved LuaTools preferences: " + ex.Message);
            }
        }
    }

    /// <summary>User-chosen Steam folder. Null = auto-detect from registry. Persisted only when set.</summary>
    public string? SteamPathOverride
    {
        get => _settings.SteamPathOverride;
        set => Update(settings => settings.SteamPathOverride = string.IsNullOrWhiteSpace(value) ? null : value);
    }

    /// <summary>Selected unlocker backend ("SteamTools" | "OpenSteamTools"), or null if never chosen.</summary>
    public string? SelectedMode
    {
        get => _settings.SelectedMode;
        set => Update(settings => settings.SelectedMode = string.IsNullOrWhiteSpace(value) ? null : value);
    }

    /// <summary>When true (default), installs don't lock manifests so apps keep auto-updating.</summary>
    public bool AutoUpdateApps
    {
        get => ReadSharedPreferences().AutoUpdateApps ?? true; // default ON
        set => Update(settings => settings.AutoUpdateApps = value);
    }

    /// <summary>Opt in to depot key donations; a secure HTTPS endpoint is also required.</summary>
    public bool DonateKeys
    {
        get => _settings.DonateKeys ?? false; // explicit opt-in
        set => Update(settings => settings.DonateKeys = value);
    }

    /// <summary>Anonymous app-launch counting is optional, off unless enabled.</summary>
    public bool AnonymousTelemetry
    {
        get => _settings.AnonymousTelemetry ?? false;
        set => Update(settings => settings.AnonymousTelemetry = value);
    }

    /// <summary>Manage-page results-per-page (default 24). 0 = "All" (single infinite scroll).</summary>
    public int ManagePageSize
    {
        get => _settings.ManagePageSize ?? 24; // default 24
        set => Update(settings => settings.ManagePageSize = value);
    }

    /// <summary>Fixes-page results-per-page (default 24). 0 = "All" (single infinite scroll).</summary>
    public int FixesPageSize
    {
        get => _settings.FixesPageSize ?? 24; // default 24
        set => Update(settings => settings.FixesPageSize = value);
    }

    /// <summary>Builds-page game-list results-per-page (default 10). 0 = "All". Smaller than the other
    /// pages' 24. This list is a narrow sidebar next to the build detail, not a full-width grid.</summary>
    public int BuildsPageSize
    {
        get => _settings.BuildsPageSize ?? 10; // default 10
        set => Update(settings => settings.BuildsPageSize = value);
    }

    /// <summary>UI language tag ("en" | "zh-Hans"), or null to follow the Windows display language.</summary>
    public string? Language
    {
        get => _settings.Language;
        set => Update(settings => settings.Language = string.IsNullOrWhiteSpace(value) ? null : value);
    }

    /// <summary>The user's Hubcap API key ("smm_…"), or null if not configured.</summary>
    public string? HubcapApiKey
    {
        get => _settings.HubcapApiKey;
        set => Update(settings => settings.HubcapApiKey = string.IsNullOrWhiteSpace(value) ? null : value);
    }

    /// <summary>When true, the app is registered to launch on Windows sign-in (default OFF).</summary>
    public bool StartWithWindows
    {
        get => _settings.StartWithWindows ?? false; // default OFF
        set => Update(settings => settings.StartWithWindows = value);
    }

    /// <summary>When true, minimizing hides the window to the system tray (default OFF).</summary>
    public bool MinimizeToTray
    {
        get => _settings.MinimizeToTray ?? false; // default OFF
        set => Update(settings => settings.MinimizeToTray = value);
    }

    /// <summary>When true, FastFetch auto-picks the first available source and downloads immediately (default OFF).</summary>
    public bool FastFetch
    {
        get => _settings.FastFetch ?? false; // default OFF
        set => Update(settings => settings.FastFetch = value);
    }

    /// <summary>
    /// How host names are resolved: "Auto" (default), "Always" or "Never". See <see cref="AppHttp"/>.
    /// </summary>
    /// <remarks>
    /// Defaults to Auto rather than off on purpose. A user whose ISP DNS-blocks lua.tools cannot reach
    /// anything in the app to discover that a setting would fix it, so an opt-in toggle would be found
    /// by everyone except the people who need it. Auto costs unaffected users nothing: the system
    /// resolver is still tried first and DoH only engages once it has actually failed.
    /// </remarks>
    public string DnsMode
    {
        get
        {
            string? mode = ReadSharedPreferences().DnsMode;
            return mode is "Always" or "Never" ? mode : "Auto";
        }
        set => Update(settings => settings.DnsMode = value);
    }

    public string UpdateChannel
    {
        get => ReadSharedPreferences().UpdateChannel == "Beta" ? "Beta" : "Stable";
        set => Update(settings => settings.UpdateChannel = value == "Beta" ? "Beta" : "Stable");
    }

    public bool AutomaticApplicationUpdates
    {
        get => ReadSharedPreferences().AutomaticApplicationUpdates ?? true;
        set => Update(settings => settings.AutomaticApplicationUpdates = value);
    }

    private AppSettings ReadSharedPreferences()
    {
        try
        {
            if (File.Exists(_filePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_filePath)) ?? _settings;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (JsonException) { }
        return _settings;
    }

    internal void Reload() => Load();

    private void Update(Action<AppSettings> change)
    {
        Directory.CreateDirectory(_dir);
        using var gate = JsonFileWriteGate.Open(_filePath);
        // Steam’s overlay and the desktop app write the same file. Merge the field being
        // changed into the latest settings so an older in-memory copy cannot overwrite it.
        Load();
        change(_settings);
        Save();
    }

    private string TmpPath => _filePath + ".tmp";
    private string BakPath => _filePath + ".bak";

    private void Load(bool preserveCorrupt = true)
    {
        // Prefer the primary file; fall back to the last-good .bak. Crucially, NEVER silently reset a
        // corrupt-but-present file to defaults (a later Save would then overwrite it and lose real data).
        // Move it aside to .corrupt so it's preserved and can't be clobbered.
        if (TryLoad(_filePath)) return;
        if (preserveCorrupt) PreserveCorrupt(_filePath);
        if (TryLoad(BakPath)) return;
        _settings = new AppSettings();
    }

    private bool TryLoad(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            if (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) is { } loaded)
            {
                _settings = loaded;
                return true;
            }
        }
        catch { /* missing / truncated / invalid JSON → caller falls through */ }
        return false;
    }

    /// <summary>A present-but-unparseable settings file is moved aside (not deleted) so its contents survive
    /// for manual recovery and a subsequent Save can't overwrite it.</summary>
    private static void PreserveCorrupt(string path)
    {
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length > 0)
                File.Move(path, path + ".corrupt", overwrite: true);
        }
        catch { /* best effort */ }
    }

    private void Save()
    {
        // Nothing worth persisting → don't leave a settings file behind.
        // Every persisted field must be listed here. A field left out is treated as "nothing worth
        // keeping", so a user whose ONLY change was that setting gets the file deleted and the setting
        // silently lost on the next save. (FixesPageSize was missing.)
        bool empty = _settings.SteamPathOverride is null
            && _settings.SelectedMode is null
            && _settings.AutoUpdateApps is null
            && _settings.DonateKeys is null
            && _settings.AnonymousTelemetry is null
            && _settings.ManagePageSize is null
            && _settings.FixesPageSize is null
            && _settings.BuildsPageSize is null
            && _settings.Language is null
            && _settings.HubcapApiKey is null
            && _settings.StartWithWindows is null
            && _settings.MinimizeToTray is null
            && _settings.FastFetch is null
            && _settings.DnsMode is null
            && _settings.UpdateChannel is null
            && _settings.AutomaticApplicationUpdates is null;
        if (empty)
        {
            foreach (var p in new[] { _filePath, BakPath, TmpPath })
                try { if (File.Exists(p)) File.Delete(p); } catch { /* best effort */ }
            return;
        }

        Directory.CreateDirectory(_dir);
        string json = JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true });

        // Atomic write: fill a temp file, then rename it over the target. A crash/kill mid-write can only
        // ever truncate the .tmp. The live settings.json is replaced by an atomic move (same-volume rename)
        // and is therefore never left half-written. (This class of loss is exactly what a forced kill during
        // a plain WriteAllText caused.) A .bak of the last good file is kept as a second recovery source.
        // settings.json includes the user's Hubcap API key. Use a UNIQUE
        // owner-only temporary file so a predictable .tmp symlink cannot
        // redirect writes, and so it is never briefly world-readable.
        string staged = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None
            };
            if (OperatingSystem.IsLinux())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var output = new FileStream(staged, options))
            using (var writer = new StreamWriter(output, new System.Text.UTF8Encoding(false)))
            {
                writer.Write(json);
                writer.Flush();
                output.Flush(flushToDisk: true);
            }
            try
            {
                if (File.Exists(_filePath))
                {
                    File.Copy(_filePath, BakPath, overwrite: true);
                    if (OperatingSystem.IsLinux())
                        File.SetUnixFileMode(BakPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
            }
            catch (IOException) { /* backup best effort; never block primary save */ }
            catch (UnauthorizedAccessException) { /* backup best effort */ }
            File.Move(staged, _filePath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(staged)) File.Delete(staged); }
            catch (IOException) { }
        }
    }
}
