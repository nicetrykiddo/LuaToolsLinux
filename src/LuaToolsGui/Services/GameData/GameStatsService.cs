using System.IO;
using SAM.Game;

namespace LuaToolsGui.Services.GameData;

/// <summary>
/// Reads and edits a game's achievements and stats from Steam's own files.
/// </summary>
/// <remarks>
/// <para>
/// Two files, both binary KeyValues in <c>&lt;steam&gt;/appcache/stats/</c>:
/// <c>UserGameStatsSchema_&lt;app&gt;.bin</c> says what exists (names, icons, which bit of which stat),
/// <c>UserGameStats_&lt;acct&gt;_&lt;app&gt;.bin</c> says what this account has
/// (<c>cache{ &lt;statId&gt;{ data, AchievementTimes{ &lt;bit&gt; = unix } } }</c>). This is exactly what OST
/// (<c>LocalAchievements.cpp</c>) and CloudRedirect (<c>stats_store.cpp</c>) read for OST-unlocked games,
/// and what SAM reads for the schema. Parsing uses SAM's vendored <see cref="KeyValue"/>, whose writer was
/// proven byte-identical against all 1,438 stats files on the dev machine before this ever wrote one.
/// </para>
/// <para>
/// On Linux the editor reads and updates Steam's local cache. Writes require Steam to be closed.
/// If a CloudRedirect cache exists for the game and account, LuaTools displays Steam's local data read-only.
/// </para>
/// </remarks>
public class GameStatsService
{
    // Not the older ".../steamcommunity/public/images/apps/" path that SAM still uses: that 404s for newer
    // apps (e.g. 5021380, every icon). This one served every app checked, old and new — 12210 through 5021380.
    private const string IconBase = "https://shared.akamai.steamstatic.com/community_assets/images/apps/";

    private readonly Func<string?> _steamPath;
    private readonly Func<bool> _isSteamRunning;
    private readonly Func<long, GameStatsEdit, CancellationToken, Task<StatsSaveResult>> _saveLive;
    private readonly Func<string> _language;
    private readonly Func<DateTimeOffset> _now;

    // Linux cannot use the Windows-only SAM SteamClient helper. File edits require Steam to
    // be fully closed so its in-memory state cannot overwrite the saved result.
    public GameStatsService(SteamService steam)
        : this(() => steam.EffectivePath, SteamService.IsSteamRunning,
               (app, edit, ct) => Task.FromResult(new StatsSaveResult(StatsSaveOutcome.Failed,
                   "Live Steam stat editing is unavailable on Linux. Close Steam before saving.")),
               () => SteamService.SteamLanguage ?? "english", () => DateTimeOffset.UtcNow)
    { }

    /// <summary>Test seam: a throwaway Steam folder, and no real process control, so a test can never
    /// write to the developer's real stats or kill their Steam.</summary>
    internal GameStatsService(Func<string?> steamPath, Func<bool> isSteamRunning,
        Func<long, GameStatsEdit, CancellationToken, Task<StatsSaveResult>> saveLive,
        Func<string> language, Func<DateTimeOffset> now)
    {
        _steamPath = steamPath;
        _isSteamRunning = isSteamRunning;
        _saveLive = saveLive;
        _language = language;
        _now = now;
    }

    // ── Paths ────────────────────────────────────────────────────────

    private string? StatsDir => _steamPath() is { } p ? Path.Combine(p, "appcache", "stats") : null;
    private string? SchemaPath(long app) => StatsDir is { } d ? Path.Combine(d, $"UserGameStatsSchema_{app}.bin") : null;
    private string? UserPath(long app, uint acct) => StatsDir is { } d ? Path.Combine(d, $"UserGameStats_{acct}_{app}.bin") : null;

    private uint? Account => SteamAccount.Current(_steamPath());

    // ── Load ─────────────────────────────────────────────────────────

    public GameStatsSnapshot Load(long appId)
    {
        uint? acct = Account;
        var schema = ReadSchema(appId);
        bool cr = acct is { } a && IsCloudRedirectManaged(_steamPath(), a, appId);
        if (schema is null)
            return new GameStatsSnapshot(appId, acct, false, cr, [], [], []);

        var (bits, values, times) = ReadUser(appId, acct);

        var statValues = schema.Stats.DistinctBy(s => s.ApiName)
            .ToDictionary(s => s.ApiName, s => values.GetValueOrDefault(s.StatId, s.Value));
        var achievements = schema.Achievements.Select(d =>
        {
            bool unlocked = (bits.GetValueOrDefault(d.StatId) >> d.Bit & 1u) == 1u;
            DateTimeOffset? at = times.TryGetValue((d.StatId, d.Bit), out uint t) && t != 0
                ? DateTimeOffset.FromUnixTimeSeconds(t) : null;
            // A recorded time means unlocked even if the bit says otherwise, same as OST's reader.
            return d with
            {
                Unlocked = unlocked || at is not null, UnlockedAt = at,
                Progress = d.Progress is { } p && statValues.TryGetValue(p.StatName, out double v) ? p with { Value = v } : d.Progress,
            };
        }).ToList();

        var stats = schema.Stats.Select(s =>
            values.TryGetValue(s.StatId, out double v) ? s with { Value = v } : s).ToList();

        return new GameStatsSnapshot(appId, acct, true, cr, achievements, stats, schema.Groups);
    }

    private sealed record Schema(List<AchievementInfo> Achievements, List<StatInfo> Stats, List<AchievementGroup> Groups);

    /// <summary>Parse the schema the way SAM's <c>LoadUserGameStatsSchema</c> does.</summary>
    private Schema? ReadSchema(long appId)
    {
        if (SchemaPath(appId) is not { } path || KeyValue.LoadAsBinary(path) is not { } root) return null;

        // Root holds a single "<appid>" section; descend to its "stats".
        var app = Child(root, appId.ToString()) ?? root.Children?.FirstOrDefault(c => Child(c, "stats") is not null);
        var stats = Child(app, "stats");
        if (stats?.Children is null) return null;

        string lang = _language();

        // DLC achievement sets: groups/<id>{ name{<lang>}, dlcappid }. Each achievement names its set by groupid.
        var groups = (Child(app, "groups")?.Children ?? [])
            .Where(g => int.TryParse(g.Name, out _))
            .Select(g => new AchievementGroup(int.Parse(g.Name), Localized(Child(g, "name"), lang, ""),
                Child(g, "dlcappid") is { } dlc && Int(dlc) > 0 ? (long?)Int(dlc) : null))
            .ToList();
        var achievements = new List<AchievementInfo>();
        var plain = new List<StatInfo>();

        foreach (var stat in stats.Children)
        {
            if (!int.TryParse(stat.Name, out int statId)) continue;
            string apiName = Str(Child(stat, "name"));
            bool isProtected = (Int(Child(stat, "permission")) & 3) != 0;

            switch (StatType(stat))
            {
                case 1: // int
                case 2: // float
                case 3: // average rate (a float)
                    plain.Add(new StatInfo(statId, apiName, Localized(Child(Child(stat, "display"), "name"), lang, apiName),
                        StatType(stat) != 1, Num(Child(stat, "default")), isProtected,
                        Int(Child(stat, "incrementonly")) != 0));
                    break;

                case 4: // achievements
                case 5: // group achievements
                    foreach (var bitsNode in stat.Children?.Where(c => c.Name.Equals("bits", StringComparison.OrdinalIgnoreCase)) ?? [])
                    foreach (var bit in bitsNode.Children ?? [])
                    {
                        if (!int.TryParse(bit.Name, out int b) || b is < 0 or > 31) continue;
                        var display = Child(bit, "display");
                        string id = Str(Child(bit, "name"));
                        string icon = Str(Child(display, "icon"));
                        string gray = Str(Child(display, "icon_gray"));
                        achievements.Add(new AchievementInfo(id, statId, b,
                            Localized(Child(display, "name"), lang, id),
                            Localized(Child(display, "desc"), lang, ""),
                            Int(Child(display, "hidden")) != 0,
                            (Int(Child(bit, "permission")) & 3) != 0 || isProtected,
                            icon.Length > 0 ? $"{IconBase}{appId}/{icon}" : null,
                            gray.Length > 0 ? $"{IconBase}{appId}/{gray}" : null,
                            false, null,
                            Child(bit, "groupid") is { } gid ? (int?)Int(gid) : null,
                            ReadProgress(Child(bit, "progress"))));
                    }
                    break;
            }
        }
        return new Schema(achievements, plain, groups);
    }

    /// <summary><c>progress{ min_val, max_val, value{ operation, operand1 } }</c>. Only "statvalue" (the bar
    /// reads one stat) is understood; anything else gets no bar rather than a wrong one.</summary>
    private static AchievementProgress? ReadProgress(KeyValue? progress)
    {
        var value = Child(progress, "value");
        if (value is null || !Str(Child(value, "operation")).Equals("statvalue", StringComparison.OrdinalIgnoreCase))
            return null;
        string stat = Str(Child(value, "operand1"));
        double min = Num(Child(progress, "min_val")), max = Num(Child(progress, "max_val"));
        return stat.Length > 0 && max > min ? new AchievementProgress(stat, min, max, min) : null;
    }

    /// <summary>New schemas write the type as a string, old ones as an int (or <c>type_int</c>).</summary>
    private static int StatType(KeyValue stat)
    {
        var node = Child(stat, "type");
        if (node is { Type: KeyValueType.String })
        {
            return Str(node).ToLowerInvariant() switch
            {
                "int" or "integer" => 1, "float" => 2, "avgrate" or "averagerate" => 3,
                "achievements" => 4, "groupachievements" => 5, _ => int.TryParse(Str(node), out int n) ? n : 0,
            };
        }
        return Child(stat, "type_int") is { } ti ? Int(ti) : Int(node);
    }

    private (Dictionary<int, uint> Bits, Dictionary<int, double> Values, Dictionary<(int, int), uint> Times)
        ReadUser(long appId, uint? acct)
    {
        var bits = new Dictionary<int, uint>();
        var values = new Dictionary<int, double>();
        var times = new Dictionary<(int, int), uint>();
        if (acct is not { } a || UserPath(appId, a) is not { } path) return (bits, values, times);

        var cache = KeyValue.LoadAsBinary(path)?.Find("cache");
        foreach (var stat in cache?.Children ?? [])
        {
            if (!int.TryParse(stat.Name, out int statId)) continue; // skip crc / PendingChanges
            if (stat.Find("data") is { } data)
            {
                bits[statId] = data.Type == KeyValueType.Float32 ? 0 : unchecked((uint)Int(data));
                values[statId] = Num(data);
            }
            foreach (var t in stat.Find("AchievementTimes")?.Children ?? [])
                if (int.TryParse(t.Name, out int bit)) times[(statId, bit)] = unchecked((uint)Int(t));
        }
        return (bits, values, times);
    }

    // ── Save ─────────────────────────────────────────────────────────

    /// <summary>Save to the local Steam cache while Steam is closed.</summary>
    public Task<StatsSaveResult> SaveAsync(long appId, GameStatsEdit edit,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(SaveToFile(appId, edit));
    }

    /// <summary>
    /// Get Steam to download a game's achievement list it has never fetched, the same way SAM does:
    /// request the game's stats, and Steam writes <c>UserGameStatsSchema_&lt;app&gt;.bin</c> as part of
    /// answering. Needs Steam running. Fetched = the list is on disk afterwards. Error = the request itself failed
    /// (so "no list" doesn't mean "no achievements"); null when Steam answered, with or without a list.
    /// </summary>
    public async Task<(bool Fetched, string? Error)> FetchSchemaAsync(long appId, CancellationToken ct = default)
    {
        if (!_isSteamRunning() || SchemaPath(appId) is not { } path) return (false, null);
        var r = await _saveLive(appId, new GameStatsEdit(new Dictionary<string, bool>(), new Dictionary<string, double>()), ct);
        if (r.Outcome != StatsSaveOutcome.SavedLive) return (false, r.Error ?? r.Outcome.ToString());

        // Steam writes the file once the helper's process has gone, not while it runs: seen landing ~0.5s
        // after the helper exited. Checking straight away read "no list" and gave up on one Steam was writing.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!File.Exists(path) && DateTime.UtcNow < deadline)
            await Task.Delay(250, ct);
        return (File.Exists(path), null);
    }

    internal static bool IsCloudRedirectManaged(string? steamPath, uint account, long appId) =>
        steamPath is not null && File.Exists(
            Path.Combine(steamPath, "cloud_redirect", "stats", account.ToString(), $"{appId}.json"));

    internal const string CloudRedirectReadOnly = "CloudRedirect manages this game's data. Local edits are disabled.";

    /// <summary>Edit Steam's stats file directly while Steam is closed.</summary>
    public StatsSaveResult SaveToFile(long appId, GameStatsEdit edit)
    {
        if (appId is <= 0 or > uint.MaxValue)
            return new(StatsSaveOutcome.Failed, "Invalid Steam App ID.");
        if (_isSteamRunning())
            return new(StatsSaveOutcome.Failed, "Steam is running; it would overwrite the file on exit.");
        if (Account is not { } acct || UserPath(appId, acct) is not { } path)
            return new(StatsSaveOutcome.Failed, "No Steam account found.");
        if (IsCloudRedirectManaged(_steamPath(), acct, appId))
            return new(StatsSaveOutcome.Failed, CloudRedirectReadOnly);
        if (ReadSchema(appId) is not { } schema)
            return new(StatsSaveOutcome.Failed, "No achievement schema for this game.");

        var achByName = schema.Achievements.ToDictionary(a => a.ApiName, StringComparer.Ordinal);
        var statByName = schema.Stats.ToDictionary(s => s.ApiName, StringComparer.Ordinal);

        // Reject the entire edit before opening a writable file; never silently ignore invalid fields.
        foreach (var (name, _) in edit.Achievements)
            if (!achByName.TryGetValue(name, out var achievement) || achievement.Protected)
                return new(StatsSaveOutcome.Failed, "Achievement is unknown or read-only: " + name);
        var existing = Load(appId);
        foreach (var (name, value) in edit.Stats)
        {
            if (!statByName.TryGetValue(name, out var stat) || stat.Protected ||
                !double.IsFinite(value) ||
                (stat.IsFloat ? Math.Abs(value) > float.MaxValue :
                    value != Math.Truncate(value) || value < int.MinValue || value > int.MaxValue))
                return new(StatsSaveOutcome.Failed, "Stat is invalid or read-only: " + name);
            if (stat.IncrementOnly &&
                existing.Stats.FirstOrDefault(s => s.ApiName == name) is { } current &&
                value < current.Value)
                return new(StatsSaveOutcome.Failed, "Increment-only stat cannot decrease: " + name);
        }
        if (edit.Achievements.Count == 0 && edit.Stats.Count == 0)
            return new(StatsSaveOutcome.Failed, "No changes to save.");

        try
        {
            KeyValue root;
            if (File.Exists(path))
            {
                root = KeyValue.LoadAsBinary(path)
                       ?? throw new InvalidDataException("The stats file couldn't be read; left untouched.");
                // One backup, ever: the first one is the pre-LuaTools original, which is the one worth keeping.
                string bak = path + ".bak";
                if (!File.Exists(bak)) File.Copy(path, bak);
            }
            else
            {
                root = Section("<root>");
            }

            var cache = GetOrAdd(root, "cache", () => Section("cache"));
            uint now = (uint)_now().ToUnixTimeSeconds();

            foreach (var (name, unlock) in edit.Achievements)
            {
                if (!achByName.TryGetValue(name, out var a)) continue;
                var stat = GetOrAdd(cache, a.StatId.ToString(), () => Section(a.StatId.ToString()));
                var data = GetOrAdd(stat, "data", () => Leaf("data", KeyValueType.Int32, 0));
                uint field = unchecked((uint)Int(data));
                field = unlock ? field | (1u << a.Bit) : field & ~(1u << a.Bit);
                data.Type = KeyValueType.Int32;
                data.Value = unchecked((int)field);

                var times = stat.Find("AchievementTimes");
                string key = a.Bit.ToString();
                if (unlock)
                {
                    times ??= Add(stat, Section("AchievementTimes"));
                    if (times.Find(key) is null) Add(times, Leaf(key, KeyValueType.Int32, unchecked((int)now)));
                }
                else
                {
                    times?.Children?.RemoveAll(t => t.Name == key);
                }
            }

            foreach (var (name, value) in edit.Stats)
            {
                if (!statByName.TryGetValue(name, out var s)) continue;
                var stat = GetOrAdd(cache, s.StatId.ToString(), () => Section(s.StatId.ToString()));
                var data = GetOrAdd(stat, "data",
                    () => Leaf("data", s.IsFloat ? KeyValueType.Float32 : KeyValueType.Int32, 0));
                // Keep whatever type Steam stored; ints stay ints.
                data.Value = data.Type == KeyValueType.Float32 ? (float)value : (object)(int)Math.Round(value);
            }

            // Nothing left for Steam to upload: the file is now the truth.
            if (cache.Find("PendingChanges") is { } pending) pending.Value = 0;

            if (_isSteamRunning())
                return new(StatsSaveOutcome.Failed, "Steam started during the edit. Close it before saving.");
            if (IsCloudRedirectManaged(_steamPath(), acct, appId))
                return new(StatsSaveOutcome.Failed, CloudRedirectReadOnly);
            root.SaveAsBinary(path);
            return new(StatsSaveOutcome.SavedToFile);
        }
        catch (Exception ex)
        {
            return new(StatsSaveOutcome.Failed, ex.Message);
        }
    }

    // ── KeyValue helpers ─────────────────────────────────────────────

    private static KeyValue? Child(KeyValue? kv, string name) =>
        kv?.Children?.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static KeyValue Section(string name) =>
        new() { Name = name, Type = KeyValueType.None, Children = [], Valid = true };

    private static KeyValue Leaf(string name, KeyValueType type, object value) =>
        new() { Name = name, Type = type, Value = value, Valid = true };

    private static KeyValue Add(KeyValue parent, KeyValue child)
    {
        (parent.Children ??= []).Add(child);
        return child;
    }

    private static KeyValue GetOrAdd(KeyValue parent, string name, Func<KeyValue> make) =>
        parent.Find(name) ?? Add(parent, make());

    private static string Str(KeyValue? kv) => kv?.Value?.ToString() ?? "";

    private static int Int(KeyValue? kv) => kv?.Value switch
    {
        int i => i,
        uint u => unchecked((int)u),
        long l => unchecked((int)l),
        ulong ul => unchecked((int)ul),
        float f => (int)f,
        string s when int.TryParse(s, out int n) => n,
        _ => 0,
    };

    private static double Num(KeyValue? kv) => kv?.Value switch
    {
        float f => f,
        string s when double.TryParse(s, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double d) => d,
        _ => Int(kv),
    };

    /// <summary>Display text in the user's Steam language, then English, then a plain string, then the
    /// fallback. Same order as SAM's <c>GetLocalizedString</c>.</summary>
    private static string Localized(KeyValue? node, string language, string fallback)
    {
        if (node is null) return fallback;
        string s = Str(Child(node, language));
        if (s.Length == 0 && language != "english") s = Str(Child(node, "english"));
        if (s.Length == 0 && node.Type == KeyValueType.String) s = Str(node);
        return s.Length > 0 ? s : fallback;
    }
}
