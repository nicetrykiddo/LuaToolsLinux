using LuaToolsGui.Services.GameData;
using SAM.Game;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class GameDataParityTests
{
    private const long AppId = 480;
    private const uint AccountId = 123;

    private static string Setup(string root)
    {
        Directory.CreateDirectory(Path.Combine(root, "config"));
        File.WriteAllText(Path.Combine(root, "config", "loginusers.vdf"), """
            "users"
            {
                "76561197960265851"
                {
                    "MostRecent" "1"
                }
            }
            """);
        return Path.Combine(root, "userdata", AccountId.ToString(), "config");
    }

    [Fact]
    public void PlaytimeCanBeReadAndChangedOfflineWithoutChangingOtherApps()
    {
        string root = Directory.CreateTempSubdirectory("lt-playtime-").FullName;
        try
        {
            string location = Setup(root);
            Directory.CreateDirectory(location);
            var source = """
                "UserLocalConfigStore"
                {
                    "Software"
                    {
                        "Valve"
                        {
                            "Steam"
                            {
                                "apps"
                                {
                                    "480" { "Playtime" "15" }
                                    "481" { "Playtime" "60" }
                                }
                            }
                        }
                    }
                }
                """;
            string file = Path.Combine(location, "localconfig.vdf");
            File.WriteAllText(file, source);
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            var service = new PlaytimeService(() => root, () => false);
            Assert.Equal(15, service.GetMinutes(AppId));
            Assert.Null(service.SetMinutes(AppId, 42));
            Assert.Equal(42, service.GetMinutes(AppId));
            Assert.Equal(60, service.GetMinutes(481));
            Assert.True(File.Exists(file + ".bak"));
            Assert.Equal(source, File.ReadAllText(file + ".bak"));
            if (OperatingSystem.IsLinux())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    File.GetUnixFileMode(file));
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    File.GetUnixFileMode(file + ".bak"));
            }
            Assert.NotNull(service.SetMinutes(AppId, -1));
            Assert.Equal(42, service.GetMinutes(AppId));
            Assert.NotNull(new PlaytimeService(() => root, () => true).SetMinutes(AppId, 30));
            Assert.Equal(42, service.GetMinutes(AppId));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static KeyValue Section(string name, params KeyValue[] nodes) =>
        new() { Name = name, Type = KeyValueType.None, Children = [.. nodes], Valid = true };

    private static KeyValue String(string name, string value) =>
        new() { Name = name, Type = KeyValueType.String, Value = value, Valid = true };

    private static string BuildSchema(string root)
    {
        string directory = Path.Combine(root, "appcache", "stats");
        Directory.CreateDirectory(directory);
        var achievement = Section("0", String("name", "ACH_WIN"),
            Section("display", String("name", "Victory"), String("desc", "Win once")));
        var bitStat = Section("2", String("type", "achievements"),
            String("name", "ACHIEVEMENTS"), Section("bits", achievement));
        var counter = Section("10", String("type", "int"), String("name", "Kills"),
            String("incrementonly", "1"), String("default", "0"));
        var protectedStat = Section("11", String("type", "float"), String("name", "ServerScore"),
            String("permission", "3"), String("default", "0"));
        Section("<root>", Section(AppId.ToString(),
            Section("stats", bitStat, counter, protectedStat)))
            .SaveAsBinary(Path.Combine(directory, $"UserGameStatsSchema_{AppId}.bin"));
        return directory;
    }

    private static GameStatsService Service(string root, bool running = false) =>
        new(() => root, () => running,
            (app, edit, ct) => Task.FromResult(new StatsSaveResult(StatsSaveOutcome.Failed)),
            () => "english", () => DateTimeOffset.FromUnixTimeSeconds(1_700_000_000));

    [Fact]
    public void AchievementsAndStatsRoundTripThroughSteamBinaryCache()
    {
        string root = Directory.CreateTempSubdirectory("lt-game-stats-").FullName;
        try
        {
            Setup(root);
            string statsDir = BuildSchema(root);
            var service = Service(root);
            var snap = service.Load(AppId);
            Assert.True(snap.HasSchema);
            Assert.Single(snap.Achievements);
            Assert.Equal(2, snap.Stats.Count);

            var result = service.SaveToFile(AppId, new GameStatsEdit(
                new Dictionary<string, bool> { ["ACH_WIN"] = true },
                new Dictionary<string, double> { ["Kills"] = 3 }));
            Assert.Equal(StatsSaveOutcome.SavedToFile, result.Outcome);
            var loaded = service.Load(AppId);
            Assert.True(Assert.Single(loaded.Achievements).Unlocked);
            Assert.Equal(3, Assert.Single(loaded.Stats, s => s.ApiName == "Kills").Value);

            string user = Path.Combine(statsDir, $"UserGameStats_{AccountId}_{AppId}.bin");
            if (OperatingSystem.IsLinux())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    File.GetUnixFileMode(user));
            byte[] original = File.ReadAllBytes(user);
            var second = service.SaveToFile(AppId, new GameStatsEdit(
                new Dictionary<string, bool> { ["ACH_WIN"] = false },
                new Dictionary<string, double> { ["Kills"] = 5 }));
            Assert.Equal(StatsSaveOutcome.SavedToFile, second.Outcome);
            Assert.False(Assert.Single(service.Load(AppId).Achievements).Unlocked);
            Assert.True(File.Exists(user + ".bak"));
            Assert.Equal(original, File.ReadAllBytes(user + ".bak"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void InvalidAndProtectedEditsNeverTouchFiles()
    {
        string root = Directory.CreateTempSubdirectory("lt-protected-stats-").FullName;
        try
        {
            Setup(root);
            var directory = BuildSchema(root);
            var service = Service(root);
            var file = Path.Combine(directory, $"UserGameStats_{AccountId}_{AppId}.bin");
            Assert.Equal(StatsSaveOutcome.Failed, service.SaveToFile(AppId,
                new(new Dictionary<string, bool> { ["NOPE"] = true },
                    new Dictionary<string, double>())).Outcome);
            Assert.Equal(StatsSaveOutcome.Failed, service.SaveToFile(AppId,
                new(new Dictionary<string, bool>(),
                    new Dictionary<string, double> { ["ServerScore"] = 10 })).Outcome);
            Assert.Equal(StatsSaveOutcome.Failed, service.SaveToFile(AppId,
                new(new Dictionary<string, bool>(),
                    new Dictionary<string, double> { ["Kills"] = double.NaN })).Outcome);
            Assert.False(File.Exists(file));
            Assert.Equal(StatsSaveOutcome.Failed, Service(root, true).SaveToFile(AppId,
                new(new Dictionary<string, bool> { ["ACH_WIN"] = true },
                    new Dictionary<string, double>())).Outcome);
            Assert.False(File.Exists(file));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void UnknownAccountCannotBeSilentlyGuessed() =>
        Assert.Null(SteamAccount.FromLoginUsers("""
            "users" { "123" { "MostRecent" "1" } }
            """));
    [Fact]
    public void InlineVdfInsertionStaysInsideTheIntendedAppBlock()
    {
        var input = "\"UserLocalConfigStore\" {\"Software\" {\"Valve\" {\"Steam\" {\"apps\" {\"480\" {\"Other\" \"yes\"} \"481\" {\"Playtime\" \"60\"}}}}}}";
        string updated = PlaytimeService.SetMinutes(input, 480, 25)!;
        Assert.StartsWith("\"UserLocalConfigStore\"", updated);
        Assert.Equal(25, PlaytimeService.GetMinutes(updated, 480));
        Assert.Equal(60, PlaytimeService.GetMinutes(updated, 481));
        updated = PlaytimeService.SetMinutes(updated, 482, 99)!;
        Assert.Equal(99, PlaytimeService.GetMinutes(updated, 482));
        Assert.Equal(25, PlaytimeService.GetMinutes(updated, 480));
    }

    [Fact]
    public void CrLfVdfInsertionPreservesWindowsStyleLineEndings()
    {
        string input = "\"UserLocalConfigStore\"\r\n{\r\n\"Software\"\r\n{\r\n\"Valve\"\r\n{\r\n\"Steam\"\r\n{\r\n\"apps\"\r\n{\r\n\"480\"\r\n{\r\n}\r\n}\r\n}\r\n}\r\n}\r\n}";
        string updated = PlaytimeService.SetMinutes(input, 480, 12)!;
        Assert.Equal(12, PlaytimeService.GetMinutes(updated, 480));
        Assert.DoesNotContain("\n", updated.Replace("\r\n", ""));
    }

    [Fact]
    public void AmbiguousOrOutOfRangeAccountsAreRejected()
    {
        const ulong baseId = 76561197960265728UL;
        string tie = "\"users\" { \"" + (baseId + 1) +
            "\" { \"timestamp\" \"10\" } \"" + (baseId + 2) +
            "\" { \"timestamp\" \"10\" } }";
        Assert.Null(SteamAccount.FromLoginUsers(tie));
        string overflow = "\"users\" { \"" + (baseId + (ulong)uint.MaxValue + 1) +
            "\" { \"MostRecent\" \"1\" } }";
        Assert.Null(SteamAccount.FromLoginUsers(overflow));
    }
    [Fact]
    public void CloudRedirectManagedStatsAreReadOnly()
    {
        string root = Directory.CreateTempSubdirectory("lt-cr-stats-").FullName;
        try
        {
            Setup(root);
            string directory = BuildSchema(root);
            var cr = Path.Combine(root, "cloud_redirect", "stats", AccountId.ToString());
            Directory.CreateDirectory(cr);
            File.WriteAllText(Path.Combine(cr, AppId + ".json"), "{}");
            var service = Service(root);
            Assert.True(service.Load(AppId).CloudRedirectManaged);
            var result = service.SaveToFile(AppId, new GameStatsEdit(
                new Dictionary<string, bool> { ["ACH_WIN"] = true },
                new Dictionary<string, double>()));
            Assert.Equal(StatsSaveOutcome.Failed, result.Outcome);
            Assert.False(File.Exists(Path.Combine(directory,
                $"UserGameStats_{AccountId}_{AppId}.bin")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
    [Fact]
    public void CloudRedirectPlaytimeBlocksOnlyTheManagedGame()
    {
        string root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string config = Setup(root);
            Directory.CreateDirectory(config);
            string path = Path.Combine(config, "localconfig.vdf");
            const string source = """
                "UserLocalConfigStore" { "Software" { "Valve" { "Steam" { "apps" {
                    "480" { "Playtime" "15" }
                    "481" { "Playtime" "60" }
                } } } } }
                """;
            File.WriteAllText(path, source);
            string cloud = Path.Combine(root, "cloud_redirect", "stats", AccountId.ToString());
            Directory.CreateDirectory(cloud);
            File.WriteAllText(Path.Combine(cloud, AppId + ".json"), "{}");

            var playtime = new PlaytimeService(() => root, () => false);
            Assert.Equal(GameStatsService.CloudRedirectReadOnly, playtime.SetMinutes(AppId, 42));
            Assert.Equal(source, File.ReadAllText(path));
            Assert.False(File.Exists(path + ".bak"));
            Assert.Null(playtime.SetMinutes(AppId + 1, 42));
            Assert.Equal(15, playtime.GetMinutes(AppId));
            Assert.Equal(42, playtime.GetMinutes(AppId + 1));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void RefusesInvalidUtf8AndUtf16WithoutTouchingSteamConfig()
    {
        string root = Directory.CreateTempSubdirectory("lt-invalid-vdf-").FullName;
        try
        {
            string location = Setup(root);
            Directory.CreateDirectory(location);
            string file = Path.Combine(location, "localconfig.vdf");
            byte[] invalid = [0xff, 0xfe, 0x20, 0x00];
            File.WriteAllBytes(file, invalid);
            var service = new PlaytimeService(() => root, () => false);
            Assert.Contains("UTF-16", service.SetMinutes(AppId, 11)!);
            Assert.Equal(invalid, File.ReadAllBytes(file));
            Assert.False(File.Exists(file + ".bak"));
            invalid = [0xc3, 0x28, 0x00];
            File.WriteAllBytes(file, invalid);
            Assert.NotNull(service.SetMinutes(AppId, 11));
            Assert.Equal(invalid, File.ReadAllBytes(file));
            Assert.False(File.Exists(file + ".bak"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void IncrementOnlyStatsCannotBeDecreased()
    {
        string root = Directory.CreateTempSubdirectory("lt-increment-only-").FullName;
        try
        {
            Setup(root);
            string directory = BuildSchema(root);
            var service = Service(root);
            var first = service.SaveToFile(AppId, new GameStatsEdit(
                new Dictionary<string, bool>(),
                new Dictionary<string, double> { ["Kills"] = 5 }));
            Assert.Equal(StatsSaveOutcome.SavedToFile, first.Outcome);
            string file = Path.Combine(directory, $"UserGameStats_{AccountId}_{AppId}.bin");
            byte[] saved = File.ReadAllBytes(file);
            var next = service.SaveToFile(AppId, new GameStatsEdit(
                new Dictionary<string, bool>(),
                new Dictionary<string, double> { ["Kills"] = 3 }));
            Assert.Equal(StatsSaveOutcome.Failed, next.Outcome);
            Assert.Equal(saved, File.ReadAllBytes(file));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

}
