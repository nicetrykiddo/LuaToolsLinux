using LuaToolsLinux;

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
}
finally
{
    Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", oldConfig);
    Environment.SetEnvironmentVariable("XDG_STATE_HOME", oldState);
    if (Directory.Exists(settingsRoot)) Directory.Delete(settingsRoot, true);
}

Console.WriteLine("All Linux core smoke tests passed.");
