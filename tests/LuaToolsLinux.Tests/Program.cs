using LuaToolsLinux;

if (args is [var liveCommand, var requestedApp] && liveCommand is "--live-source" or "--live-import")
{
    var id = SteamActions.ParseAppId(requestedApp) ?? throw new ArgumentException("Invalid app ID.");
    using var account = new AuthSession();
    if (!account.SignedIn) throw new InvalidOperationException("Sign in from the Linux app first.");
    _ = await account.ValidTokenAsync();
    using var sources = new ManifestSourceClient(account);
    var available = await sources.CheckSourcesAsync(id);
    foreach (var (name, status) in available)
        Console.WriteLine($"{name}: {status}");
    Console.WriteLine($"PASS: authenticated session and source lookup for app {id}");
    if (liveCommand == "--live-import")
    {
        var source = available.FirstOrDefault(s => s.Value.Equals("available", StringComparison.OrdinalIgnoreCase)).Key
            ?? throw new InvalidOperationException("No available source to import.");
        var fixture = Path.Combine(Path.GetTempPath(), "opal-tangerine-" + Guid.NewGuid().ToString("N"));
        var steam = Path.Combine(fixture, "Steam");
        string? staged = null;
        try
        {
            Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
            File.WriteAllText(Path.Combine(steam, "steam.sh"), "");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            staged = await sources.DownloadAsync(id, source, timeout.Token);
            var report = new ArtifactImporter(steam, true, new BuildStore(steam, Path.Combine(fixture, "builds")))
                .Import(staged, id);
            if (!report.Success || !report.LuaInstalled || report.AppId != id ||
                !File.Exists(Path.Combine(steam, "config", "stplug-in", id + ".lua")))
                throw new InvalidDataException("Downloaded package did not import for app " + id + ". " +
                    string.Join("; ", report.Errors));
            Console.WriteLine($"PASS: downloaded {source} and imported app {id} into an isolated Steam fixture");
        }
        finally
        {
            if (staged is not null) File.Delete(staged);
            if (Directory.Exists(fixture)) Directory.Delete(fixture, true);
        }
    }
    return;
}

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception("FAIL: " + message);
    Console.WriteLine("PASS: " + message);
}

var parsed = Vdf.Parse("""
    // test comment
    "Root" {
      "name" "Quoted \"value\""
      "path" "C:\\Steam"
      "nested" { "manifest" "123" }
      "dupe" "one"
      "dupe" "two"
    }
    """).Get("root")!;
Check(parsed.Text("name") == "Quoted \"value\"", "escaped quotes");
Check(parsed.Text("path") == @"C:\Steam", "escaped slash");
Check(parsed.Get("nested")?.Text("manifest") == "123", "nested fields");
Check(parsed.Entries.Count(p => p.Key == "dupe") == 2, "duplicate keys");
try { Vdf.Parse("\"broken\" {"); throw new Exception("FAIL: malformed input accepted"); }
catch (FormatException) { Console.WriteLine("PASS: malformed input rejected"); }

Check(SteamActions.ParseAppId("123") == "123", "plain app ID");
Check(SteamActions.ParseAppId("https://store.steampowered.com/app/123/Game/") == "123", "store URL");
Check(SteamActions.ParseAppId("https://steamdb.info/app/123/") == "123", "SteamDB URL");
Check(SteamActions.ParseAppId("https://store.steampowered.com.evil.example/app/123/") is null, "spoofed URL rejected");
Check(SteamActions.ParseAppId("0") is null && SteamActions.ParseAppId("123;sh") is null, "invalid ID rejected");
Check(SteamActions.ParseAppId("https://store.steampowered.com:444/app/123/") is null, "nondefault port rejected");
Check(SteamActions.FormatSize(1024) == "1 KiB", "byte formatting");

string root = Path.Combine(Path.GetTempPath(), "luatools-test-" + Guid.NewGuid().ToString("N"));
try
{
    string steam = Path.Combine(root, "Steam");
    string secondary = Path.Combine(root, "External Library");
    string missing = Path.Combine(root, "missing");
    Directory.CreateDirectory(Path.Combine(steam, "steamapps", "common", "Demo"));
    Directory.CreateDirectory(Path.Combine(secondary, "steamapps"));
    File.WriteAllText(Path.Combine(steam, "steam.sh"), "");
    File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
        "\"libraryfolders\" { \"0\" { \"path\" \"" + steam + "\" } \"1\" { \"path\" \"" + secondary +
        "\" } \"2\" \"" + missing + "\" }");
    File.WriteAllText(Path.Combine(steam, "steamapps", "appmanifest_123.acf"), """
        "AppState" {
          "appid" "123" "name" "Demo" "installdir" "Demo" "buildid" "456"
          "SizeOnDisk" "2048" "StateFlags" "4"
          "InstalledDepots" { "321" { "manifest" "987" "size" "1024" } }
        }
        """);
    File.WriteAllText(Path.Combine(secondary, "steamapps", "appmanifest_789.acf"), """
        "AppState" { "appid" "789" "name" "Pending" "installdir" "../escape"
          "BytesDownloaded" "50" "BytesToDownload" "100" }
        """);
    File.WriteAllText(Path.Combine(secondary, "steamapps", "appmanifest_111.acf"), "\"AppState\" {");
    Check(SteamLibrary.IsSteamRoot(steam), "native Steam root");
    var snapshot = SteamLibrary.ReadInstalled(steam);
    Check(snapshot.Games.Count == 2, "multiple libraries and malformed manifest isolation");
    var demo = snapshot.Games.Single(g => g.AppId == "123");
    Check(demo.IsInstalled && demo.BuildId == "456", "installed state and build");
    Check(demo.Depots.Single().Manifest == "987", "nested depot metadata");
    var pending = snapshot.Games.Single(g => g.AppId == "789");
    Check(pending.HasPendingDownload && pending.InstallPath is null, "pending bytes and traversal rejection");
    Check(snapshot.Warnings.Count == 2, "unavailable library and malformed manifest warnings");
}
finally { if (Directory.Exists(root)) Directory.Delete(root, true); }

string settingsRoot = Path.Combine(Path.GetTempPath(), "luatools-settings-" + Guid.NewGuid().ToString("N"));
var oldConfig = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
var oldState = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
try
{
    Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", settingsRoot);
    Environment.SetEnvironmentVariable("XDG_STATE_HOME", settingsRoot);
    LocalSettings.SaveSteamPath("/tmp/Steam");
    Check(LocalSettings.ReadSteamPath(out var warning) == "/tmp/Steam" && warning is null, "settings round trip");
    File.WriteAllText(Path.Combine(AppPaths.ConfigRoot, "settings.json"), "{ broken");
    Check(LocalSettings.ReadSteamPath(out warning) is null && warning is not null, "corrupt settings recovery");
    Check(Directory.GetFiles(AppPaths.ConfigRoot, "settings.json.invalid-*").Length == 1, "corrupt settings backed up");
    LocalSettings.SaveSteamPath(null);
    Check(LocalSettings.ReadSteamPath(out warning) is null && warning is null, "automatic detection setting");
    AppPaths.Log(new IOException("log permissions check"));
    Check(File.GetUnixFileMode(AppPaths.StateRoot) ==
        (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute) &&
        File.GetUnixFileMode(AppPaths.LogFile) ==
        (UnixFileMode.UserRead | UnixFileMode.UserWrite), "diagnostic logs stay private");
}
finally
{
    Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", oldConfig);
    Environment.SetEnvironmentVariable("XDG_STATE_HOME", oldState);
    if (Directory.Exists(settingsRoot)) Directory.Delete(settingsRoot, true);
}


string importRoot = Path.Combine(Path.GetTempPath(), "luatools-import-" + Guid.NewGuid().ToString("N"));
try
{
    string steam = Path.Combine(importRoot, "Steam");
    string artifacts = Path.Combine(importRoot, "in");
    string builds = Path.Combine(importRoot, "builds");
    string live = Path.Combine(steam, "config", "stplug-in", "123.lua");
    Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
    Directory.CreateDirectory(artifacts);
    File.WriteAllText(Path.Combine(steam, "steam.sh"), "");
    var store = new BuildStore(steam, builds);
    var automatic = new ArtifactImporter(steam, true, store);
    string defaultLua = Path.Combine(artifacts, "123.lua");
    string buildLua = Path.Combine(artifacts, "123_456.lua");
    File.WriteAllText(defaultLua, "addappid(123)\nsetManifestid(321, \"987\")\n-- setManifestid(444, \"999\")");
    File.WriteAllText(buildLua, "addappid(123)\nsetManifestid(321, \"456\")");
    Check(automatic.Import(defaultLua).Success, "default Lua import");
    Check(File.Exists(live) && File.ReadAllText(live).Contains("-- setManifestid(321"), "default unpins manifests");
    Check(File.ReadAllText(live).Contains("-- setManifestid(444"), "existing comments retained");
    Check(automatic.Import(buildLua).Success, "named build import");
    Check(File.ReadAllText(live).Contains("\nsetManifestid(321"), "named build pins preserved");
    var versions = store.List("123");
    Check(versions.Count >= 2 && versions.Any(v => v.BuildId == "456"), "variant backups and metadata");
    var previous = versions.First(v => v.BuildId is null);
    store.Activate("123", previous.Hash);
    Check(store.ActiveHash("123") == previous.Hash, "activate previous build");
    Check(store.LiveApps().Contains("123"), "enumerate imported Lua");

    string manifest = Path.Combine(artifacts, "321_987.manifest");
    using (var writer = new BinaryWriter(File.Create(manifest)))
    {
        writer.Write(0x1F4812BEu);
        writer.Write(6u);
        writer.Write(new byte[] { 0x08, 0xC1, 0x02, 0x10, 0xDB, 0x07 });
    }
    Check(ManifestIdentity.Matches(manifest, "321_987.manifest"), "manifest metadata identity");
    Check(!ManifestIdentity.Matches(manifest, "321_888.manifest"), "manifest metadata mismatch");
    Check(automatic.Import(manifest).Success, "raw depot manifest import");
    Check(File.Exists(Path.Combine(steam, "depotcache", "321_987.manifest")), "correct Steam depotcache target");
    Check(automatic.Import(manifest).Success, "existing valid manifest reused");

    string fake = Path.Combine(artifacts, "321_888.manifest");
    File.Copy(manifest, fake);
    Check(!automatic.Import(fake).Success, "reject renamed or corrupt manifest");
    Check(!File.Exists(Path.Combine(steam, "depotcache", "321_888.manifest")), "invalid manifest not written");
    string zipPath = Path.Combine(artifacts, "123.zip");
    using (var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
    {
        var lua = zip.CreateEntry("subdir/123_789.lua");
        using (var writer = new StreamWriter(lua.Open())) writer.Write("addappid(123)\nsetManifestid(321, \"987\")");
        var mf = zip.CreateEntry("subdir/321_987.manifest");
        using var src = File.OpenRead(manifest);
        using var dst = mf.Open();
        src.CopyTo(dst);
    }
    var result = automatic.Import(zipPath);
    Check(result.Success && result.LuaInstalled && result.Manifests == 1, "zip Lua and depot manifest import");
    Check(store.List("123").Any(v => v.BuildId == "789"), "zip entry build ID preserved");
    string badResponse = Path.Combine(artifacts, "error.zip");
    File.WriteAllText(badResponse, "upstream error: source unavailable");
    var beforeError = BuildStore.Hash(live);
    Check(!automatic.Import(badResponse, "123").Success && BuildStore.Hash(live) == beforeError,
        "successful HTTP error body cannot replace a live Lua");
    File.WriteAllText(badResponse, "-- addappid(123)\naddappid(456)\n");
    Check(!automatic.Import(badResponse, "123").Success && BuildStore.Hash(live) == beforeError,
        "commented or mismatched app IDs cannot replace a live Lua");
    string bareResponse = Path.Combine(artifacts, "2406770.zip");
    File.WriteAllText(bareResponse, "-- generated source\naddappid(2406770)\n");
    Check(automatic.Import(bareResponse, "2406770").Success &&
        File.Exists(Path.Combine(steam, "config", "stplug-in", "2406770.lua")),
        "app 2406770 bare Lua response imports into Steam fixture");
    store.RemoveLive("123");
    Check(!File.Exists(live) && store.List("123").Count >= 3, "remove live with recovery backup");
    Check(!automatic.Import(Path.Combine(artifacts, "missing.zip")).Success, "missing file handled");
}
finally
{
    if (Directory.Exists(importRoot)) Directory.Delete(importRoot, true);
}


string integrationRoot = Path.Combine(Path.GetTempPath(), "luatools-integrate-" + Guid.NewGuid().ToString("N"));
try
{
    var steam = Path.Combine(integrationRoot, "Steam");
    var scripts = Path.Combine(steam, "config", "stplug-in");
    Directory.CreateDirectory(scripts);
    Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
    File.WriteAllText(Path.Combine(steam, "steam.sh"), "");
    var config = Path.Combine(steam, "config", "config.vdf");
    string content = "\"InstallConfigStore\"\n{\n\"depots\"\n{\n\"222\"\n{\n\"DecryptionKey\"\t\"" +
        new string('a', 64) + "\"\n}\n}\n\"account\" \"caf\u00e9\u00ff\"\n}";
    var original = System.Text.Encoding.Latin1.GetBytes(content);
    File.WriteAllBytes(config, original);
    File.WriteAllText(Path.Combine(scripts, "123.lua"), "addappid(222, 1, \"" + new string('a', 64) +
        "\")\naddappid(321, 1, \"" + new string('b', 64) + "\")\n-- addappid(444, 1, \"" +
        new string('c', 64) + "\")");
    var preview = DepotKeySync.Sync(steam, preview: true, steamRunning: () => false);
    Check(preview.Success && preview.Added == 1 && preview.AlreadyPresent == 1, "depot key preview");
    Check(File.ReadAllBytes(config).SequenceEqual(original), "key preview does not modify config");
    var blocked = DepotKeySync.Sync(steam, preview: false, steamRunning: () => true);
    Check(!blocked.Success && File.ReadAllBytes(config).SequenceEqual(original), "running Steam blocks changes");
    var synced = DepotKeySync.Sync(steam, preview: false, steamRunning: () => false);
    Check(synced.Success && synced.Added == 1 && synced.Backup is not null, "atomic depot key synchronization");
    Check(File.ReadAllBytes(synced.Backup!).SequenceEqual(original), "config backup byte-for-byte");
    var updated = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(config));
    Check(updated.Contains("caf\u00e9\u00ff") && updated.Contains(new string('b', 64)), "non-UTF8 data and added key preserved");
    Check(!updated.Contains(new string('c', 64)), "commented Lua keys ignored");
    var again = DepotKeySync.Sync(steam, preview: false, steamRunning: () => false);
    Check(again.Success && again.Added == 0 && again.AlreadyPresent == 2, "idempotent depot sync");
}
finally
{
    if (Directory.Exists(integrationRoot)) Directory.Delete(integrationRoot, true);
}


string fixesRoot = Path.Combine(Path.GetTempPath(), "luatools-fixes-test-" + Guid.NewGuid().ToString("N"));
try
{
    var steam = Path.Combine(fixesRoot, "Steam");
    var game = Path.Combine(steam, "steamapps", "common", "Test Game");
    var input = Path.Combine(fixesRoot, "files");
    Directory.CreateDirectory(game);
    Directory.CreateDirectory(input);
    File.WriteAllText(Path.Combine(steam, "steam.sh"), "");
    File.WriteAllText(Path.Combine(steam, "steamapps", "appmanifest_123.acf"), """
        "AppState" { "appid" "123" "name" "Test Game" "installdir" "Test Game"
          "buildid" "8" "StateFlags" "4" }
        """);
    var target = Path.Combine(game, "bin", "steam_api64.dll");
    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
    File.WriteAllText(target, "original");
    var archive = Path.Combine(input, "game-fix.zip");
    using (var zip = System.IO.Compression.ZipFile.Open(archive, System.IO.Compression.ZipArchiveMode.Create))
    {
        var existing = zip.CreateEntry("bin/steam_api64.dll");
        using (var writer = new StreamWriter(existing.Open())) writer.Write("replacement");
        var added = zip.CreateEntry("new.txt");
        using (var writer = new StreamWriter(added.Open())) writer.Write("added");
    }
    var fixes = new GameFixInstaller(steam);
    var preview = fixes.Preview("123", "fix:1", archive);
    Check(preview.Added == 1 && preview.Modified == 1 &&
        preview.GamePath == Path.GetFullPath(game), "fix preview identifies correct Steam game folder");
    Check(File.ReadAllText(target) == "original", "fix preview never changes game files");
    var applied = fixes.Apply("123", "fix:1", archive);
    Check(applied.Success && File.ReadAllText(target) == "replacement" &&
        File.ReadAllText(Path.Combine(game, "new.txt")) == "added", "fix copies files to Steam game");
    Check(fixes.IsApplied("123", "fix:1"), "fix journal identifies applied fix");
    Check(File.ReadAllText(Path.Combine(game, ".luatools-fix", "fix_1", "bin", "steam_api64.dll.bak")) == "original",
        "modified game binaries have per-path backups");
    var rejectedRepeat = fixes.Apply("123", "fix:1", archive);
    Check(!rejectedRepeat.Success && File.ReadAllText(target) == "replacement", "fix reapply blocked");
    File.WriteAllText(target, "user-change");
    Check(!fixes.Revert("123", "fix:1").Success &&
        File.ReadAllText(target) == "user-change" && fixes.IsApplied("123", "fix:1"),
        "fix revert refuses modified game files and retains journal");
    File.WriteAllText(target, "replacement");
    var reverted = fixes.Revert("123", "fix:1");
    Check(reverted.Success && File.ReadAllText(target) == "original" &&
        !File.Exists(Path.Combine(game, "new.txt")) && !fixes.IsApplied("123", "fix:1"),
        "fix revert restores originals and removes added files");

    var slip = Path.Combine(input, "slip.zip");
    using (var zip = System.IO.Compression.ZipFile.Open(slip, System.IO.Compression.ZipArchiveMode.Create))
    {
        var entry = zip.CreateEntry("../escape.txt");
        using var writer = new StreamWriter(entry.Open());
        writer.Write("escape");
    }
    Check(!fixes.Apply("123", "traversal", slip).Success &&
        !File.Exists(Path.Combine(steam, "steamapps", "escape.txt")),
        "fix archive path traversal rejected");

    var reserved = Path.Combine(input, "journal.zip");
    using (var zip = System.IO.Compression.ZipFile.Open(reserved, System.IO.Compression.ZipArchiveMode.Create))
    {
        var entry = zip.CreateEntry(".luatools-fix/fake.json");
        using var writer = new StreamWriter(entry.Open());
        writer.Write("fake");
    }
    Check(!fixes.Apply("123", "reserved", reserved).Success &&
        !File.Exists(Path.Combine(game, ".luatools-fix", "fake.json")), "fix archive cannot overwrite fix records");

    var duplicate = Path.Combine(input, "duplicate.zip");
    using (var zip = System.IO.Compression.ZipFile.Open(duplicate, System.IO.Compression.ZipArchiveMode.Create))
    {
        foreach (string path in new[] { "DATA/Config.ini", "data/config.INI" })
        {
            var entry = zip.CreateEntry(path);
            using var writer = new StreamWriter(entry.Open());
            writer.Write("duplicate");
        }
    }
    Check(!fixes.Apply("123", "duplicate", duplicate).Success, "duplicate archive entries rejected");

    var outside = Path.Combine(fixesRoot, "outside.txt");
    File.WriteAllText(outside, "untouched");
    var linkPath = Path.Combine(game, "linked");
    File.CreateSymbolicLink(linkPath, outside);
    var linkZip = Path.Combine(input, "symlink.zip");
    using (var zip = System.IO.Compression.ZipFile.Open(linkZip, System.IO.Compression.ZipArchiveMode.Create))
    {
        var entry = zip.CreateEntry("linked");
        using var writer = new StreamWriter(entry.Open());
        writer.Write("evil");
    }
    Check(!fixes.Apply("123", "symlink", linkZip).Success &&
        File.ReadAllText(outside) == "untouched", "symlink in game folder rejected");

    var pinned = Path.Combine(input, "123.lua");
    File.WriteAllText(pinned, "addappid(123)\nsetManifestid(321, \"987\")");
    var importer = new ArtifactImporter(steam, true, new BuildStore(steam, Path.Combine(fixesRoot, "vault")));
    Check(importer.Import(pinned, "123", forceLocked: true).Success &&
        File.ReadAllText(Path.Combine(steam, "config", "stplug-in", "123.lua")).Contains("\nsetManifestid(321"),
        "Fixes manifest pins preserved despite auto-update setting");

    var mismatch = Path.Combine(input, "456.lua");
    File.WriteAllText(mismatch, "addappid(456)");
    Check(!importer.Import(mismatch, "123").Success &&
        !File.ReadAllText(Path.Combine(steam, "config", "stplug-in", "123.lua")).Contains("addappid(456)"),
        "mismatched app ID cannot overwrite another game's Lua");
}
finally
{
    if (Directory.Exists(fixesRoot)) Directory.Delete(fixesRoot, true);
}


string authRoot = Path.Combine(Path.GetTempPath(), "luatools-auth-test-" + Guid.NewGuid().ToString("N"));
try
{
    var storePath = Path.Combine(authRoot, "session.json");
    var store = new SessionStore(storePath);
    var stored = new StoredSession(new string('a', 32), new string('b', 32),
        DateTimeOffset.UtcNow.AddMinutes(30), "tester@example.invalid");
    store.Save(stored);
    Check((File.GetUnixFileMode(storePath) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead)) == 0,
        "auth session persists with private permissions");
    using (var account = new AuthSession(store))
        Check(account.SignedIn && account.Email == stored.Email, "auth state restored after app starts");
    Check(File.Exists(storePath), "closing app retains login");
    using (var account = new AuthSession(store))
    {
        Check(account.SignedIn, "auth session survives application restart");
        account.SignOut();
        Check(!account.SignedIn && !File.Exists(storePath), "sign out clears persisted login");
    }
    store.Save(stored);
    File.SetUnixFileMode(storePath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
    Check(store.Load() is null, "insecure token file permissions rejected");
}
finally
{
    if (Directory.Exists(authRoot)) Directory.Delete(authRoot, true);
}

var accessTokenSample = new string('a', 60);
var refreshTokenSample = new string('b', 50);
var directSession = AuthSession.ParseTokenPayload(System.Text.Json.JsonSerializer.Serialize(new
{
    access_token = accessTokenSample,
    refresh_token = refreshTokenSample,
    expires_in = 3600,
    user = new { email = "example@example.invalid" }
}));
Check(directSession.AccessToken == accessTokenSample &&
    directSession.RefreshToken == refreshTokenSample && directSession.ExpiresIn == 3600,
    "Supabase PKCE direct token response decoded");
var wrappedSession = AuthSession.ParseTokenPayload(System.Text.Json.JsonSerializer.Serialize(new
{
    data = new { session = new { access_token = accessTokenSample, refresh_token = refreshTokenSample, expires_in = 120 } }
}));
Check(wrappedSession.AccessToken == accessTokenSample && wrappedSession.ExpiresIn == 120,
    "wrapped session payload decoded");
try
{
    AuthSession.ParseTokenPayload("{\"user\":{\"id\":\"abc\"},\"error_code\":\"session_not_created\"}");
    Check(false, "missing tokens never count as login");
}
catch (InvalidDataException ex)
{
    Check(ex.Message.Contains("session_not_created") && !ex.Message.Contains(accessTokenSample),
        "missing tokens report safe diagnostic without token leakage");
}

var shortRefreshSample = "abc123";
var shortRefreshSession = AuthSession.ParseTokenPayload(System.Text.Json.JsonSerializer.Serialize(new
{
    access_token = accessTokenSample,
    refresh_token = shortRefreshSample,
    expires_in = 3600,
    user = new { email = "tester@example.invalid" }
}));
Check(shortRefreshSession.RefreshToken == shortRefreshSample,
    "short Supabase refresh tokens accepted without arbitrary minimum length");
var shortStoreRoot = Path.Combine(Path.GetTempPath(), "luatools-short-refresh-" + Guid.NewGuid().ToString("N"));
try
{
    var shortStore = new SessionStore(Path.Combine(shortStoreRoot, "session.json"));
    shortStore.Save(new StoredSession(accessTokenSample, shortRefreshSample,
        DateTimeOffset.UtcNow.AddHours(1), "tester@example.invalid"));
    using var restored = new AuthSession(shortStore);
    Check(restored.SignedIn, "short refresh token survives application restart");
}
finally
{
    if (Directory.Exists(shortStoreRoot)) Directory.Delete(shortStoreRoot, true);
}
foreach (var invalidRefresh in new[] { "", " ", "\t" })
{
    try
    {
        AuthSession.ParseTokenPayload(System.Text.Json.JsonSerializer.Serialize(new
            { access_token = accessTokenSample, refresh_token = invalidRefresh }));
        Check(false, "empty or whitespace-only refresh token rejected");
    }
    catch (InvalidDataException)
    {
        Check(true, "empty or whitespace-only refresh token rejected");
    }
}

Console.WriteLine("All Linux core smoke tests passed.");
