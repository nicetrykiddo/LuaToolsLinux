using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SaveBackupToolTests
{
    [Fact]
    public void PreviewNeverSyncsOrWrites()
    {
        Assert.Equal(new[] { "backup", "--preview", "--no-cloud-sync", "--api", "--", "Portal 2" },
            SaveBackupTool.BackupArguments("Portal 2", true, true));
    }

    [Fact]
    public void ResolveSteamIdBeforeExactTitleAndIgnoreStderrWhileParsing()
    {
        Assert.Equal(new[] { "find", "--backup", "--api", "--steam-id", "620", "--", "Portal II" },
            SaveBackupTool.LookupArguments(620, "Portal II"));
        Assert.Equal("Portal 2", SaveBackupTool.MatchedTitle(new(0,
            """{"games":{"Portal 2":{"score":1.0}}}""", "Manifest warning")));
        Assert.Null(SaveBackupTool.MatchedTitle(new(0,
            """{"games":{"Portal 2":{},"Portal":{}}}""", "")));
    }

    [Fact]
    public void PreviewListsOnlyValidSavesAndPreservesWarnings()
    {
        var preview = SaveBackupTool.ReadPreview(new(0, """
            {"games":{"Game":{"decision":"Processed","files":{
                "/example/actual-save":{"change":"New","bytes":0},
                "/example/ignored":{"ignored":true},
                "/example/failed":{"failed":true},
                "/example/deleted":{"change":"Removed"}
            },"registry":{}}}}
            """, "Manifest warning"), "Game");

        Assert.True(preview.HasSaves);
        Assert.Equal("/example/actual-save" + Environment.NewLine + "Manifest warning", preview.Report);
    }

    [Theory]
    [InlineData(0, """{"games":{}}""", false)]
    [InlineData(0, """{"games":{"Game":{"decision":"Ignored","files":{"/save":{}}}}}""", false)]
    [InlineData(0, """{"games":{"Game":{"decision":"Processed","files":{},"registry":{}}}}""", false)]
    [InlineData(0, """{"games":{"Other":{"decision":"Processed","files":{"/save":{}}}}}""", false)]
    [InlineData(0, "truncated or malformed output", null)]
    [InlineData(1, """{"games":{}}""", null)]
    public void EmptyOrUnverifiedPreviewsCannotAuthorizeBackup(int exitCode, string output, bool? expected)
    {
        Assert.Equal(expected, SaveBackupTool.ReadPreview(new(exitCode, output, "Diagnostic"), "Game").HasSaves);
    }

    [Theory]
    [InlineData(true, "--cloud-sync")]
    [InlineData(false, "--no-cloud-sync")]
    public void BackupUsesPromptsAndRespectsRetentionSettings(bool cloud, string expected)
    {
        var args = SaveBackupTool.BackupArguments("Portal 2", false, cloud);
        Assert.Contains(expected, args);
        Assert.Contains("--gui", args);
        Assert.Contains("--ask-downgrade", args);
        Assert.DoesNotContain("--full-limit", args);
        Assert.DoesNotContain("--force", args);
    }

    [Theory]
    [InlineData("")]
    [InlineData("--force")]
    [InlineData("A\nB")]
    public void RejectsEmptyOrOptionLikeTitle(string title)
    {
        Assert.Throws<ArgumentException>(() => SaveBackupTool.BackupArguments(title, false, false));
    }

    [Fact]
    public void FlatpakAndGameTitleArePassedAsSeparateArguments()
    {
        var tool = new SaveBackupTool.Tool("/usr/bin/flatpak", ["run", SaveBackupTool.FlatpakId]);
        var info = SaveBackupTool.CreateStartInfo(tool, SaveBackupTool.BackupArguments("Game; echo test", true, false), true);
        Assert.False(info.UseShellExecute);
        Assert.Equal("Game; echo test", info.ArgumentList.Last());
        Assert.Equal("run", info.ArgumentList.First());
    }
}
