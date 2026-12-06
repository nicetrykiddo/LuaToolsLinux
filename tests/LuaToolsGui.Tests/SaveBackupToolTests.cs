using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SaveBackupToolTests
{
    [Fact]
    public void PreviewNeverSyncsOrWrites()
    {
        Assert.Equal(new[] { "backup", "--preview", "--no-cloud-sync", "--", "Portal 2" },
            SaveBackupTool.BackupArguments("Portal 2", true, true));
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
