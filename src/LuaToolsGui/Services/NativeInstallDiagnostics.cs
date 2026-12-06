namespace LuaToolsGui.Services;

/// <summary>
/// Non-secret facts captured with an install failure. A Steam error identifies
/// the rejecting subsystem, not necessarily the underlying SLSsteam/plugin cause.
/// </summary>
internal static class NativeInstallDiagnostics
{
    internal static string ForAttempt(long appId, string steamResult,
        SlsGameRegistration.Prepared registration, LuaContents lua, SteamService steam)
    {
        int activePins = lua.Entries.Count(entry => entry.HasKey && entry.ManifestId is not null);
        var requestCodeIds = ReadManifestRequestCodeIds(registration.Text);
        int pinsWithCodes = lua.Entries
            .Where(entry => entry.HasKey && entry.ManifestId is not null)
            .Count(entry => requestCodeIds.Contains(entry.ManifestId!));
        int cachedPins = 0;
        string? depotCache = steam.DepotCacheDir;
        if (depotCache is not null)
        {
            foreach (var entry in lua.Entries)
            {
                if (!entry.HasKey || entry.ManifestId is null) continue;
                try
                {
                    if (File.Exists(Path.Combine(depotCache,
                        $"{entry.Id}_{entry.ManifestId}.manifest"))) cachedPins++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                    or ArgumentException) { }
            }
        }

        string manifestState = "unknown";
        if (steam.EffectivePath is string root)
        {
            try
            {
                string manifest = Path.Combine(root, "steamapps", $"appmanifest_{appId}.acf");
                var file = new FileInfo(manifest);
                manifestState = !file.Exists ? "absent" :
                    file.Length == 0 ? "zero bytes" : $"present ({file.Length} bytes)";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        return string.Join("\n", new[]
        {
            $"AppID: {appId}",
            $"Steam result: {steamResult}",
            $"SLSsteam config rewritten: {(registration.ConfigChanged ? "yes" : "no")}",
            $"Registered depots: {registration.DepotCount}",
            $"Registered DLCs: {registration.DlcCount}",
            $"Active manifest pins: {activePins}",
            $"Cached pinned manifests: {cachedPins}/{activePins}",
            $"Manifest request codes in config: {requestCodeIds.Count}",
            $"Pinned manifests with request codes: {pinsWithCodes}/{activePins}",
            $"Lua app tokens: {lua.AppTokens.Count}",
            $"Steam appmanifest: {manifestState}"
        });
    }

    private static HashSet<string> ReadManifestRequestCodeIds(string yaml)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        bool inside = false;
        foreach (string raw in yaml.Replace("\r\n", "\n").Split('\n'))
        {
            if (raw.StartsWith("MRCIds:", StringComparison.Ordinal))
            {
                inside = true;
                continue;
            }
            if (inside && raw.Length > 0 && !char.IsWhiteSpace(raw[0]))
                inside = false;
            if (!inside) continue;
            string line = raw.Trim();
            int colon = line.IndexOf(':');
            if (colon < 1 || line.StartsWith('#')) continue;
            string key = line[..colon].Trim(' ', '\'', '"');
            if (ulong.TryParse(key, out _) && line[(colon + 1)..].Trim().Length > 0)
                ids.Add(key);
        }
        return ids;
    }
}
