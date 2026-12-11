using LuaToolsGui.Services;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// Which row the build switcher treats as live. This shipped broken: mid-edit the live lua matches no
/// stored variant, nothing was active, and the selection fell through to whatever sorted first. Moving
/// the user off the build they were editing and routing their next depot toggle into the Default's
/// stored copy instead of the live file.
/// </summary>
public class BuildsActiveHashTests
{
    private static LuaVariant Variant(string hash, string kind = LuaVariantKind.Build) =>
        new(hash, kind, null, null, DateTime.UtcNow, null, new Dictionary<string, string>(), 0, 0);

    private static readonly LuaVariant Build = Variant("aaa");
    private static readonly LuaVariant Default = Variant("bbb", LuaVariantKind.Default);
    private static readonly IReadOnlyList<LuaVariant> Stored = [Build, Default];

    [Theory]
    [InlineData("3682289723492604685", "1046445221056998967", null, "3682289723492604685")]
    [InlineData(null, "1046445221056998967", "3682289723492604685", "1046445221056998967")]
    [InlineData(null, null, "3682289723492604685", "3682289723492604685")]
    public void DepotDownloadUsesActivePinBeforePublicManifest(string? pin, string? current, string? commented,
        string expected)
    {
        var row = new DepotRow(2406771, "Game files", "", false, false, "", pin, commented, current);
        Assert.Equal(expected, row.DownloadManifestId);
    }

    [Theory]
    [InlineData("26707677", "build-26707677")]
    [InlineData("26975234", "build-26975234")]
    [InlineData(null, null)]
    [InlineData("../another-folder", null)]
    public void OlderBuildsUseSeparateSafeDownloadFolders(string? buildId, string? child)
    {
        string root = Path.Combine(Path.GetTempPath(), "downloads");
        string expected = Path.Combine(root, "LuaTools Depots", "2406770");
        if (child is not null) expected = Path.Combine(expected, child);

        Assert.Equal(expected, BuildsViewModel.DefaultDepotFolder(root, 2406770, buildId));
    }

    [Fact]
    public void DepotKeysPreferTheSelectedSavedVersion()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string plugin = Directory.CreateDirectory(Path.Combine(root.FullName, "config", "stplug-in")).FullName;
            const long app = 2406770;
            const long depot = 2406771;
            string currentKey = new('a', 64);
            string savedKey = new('b', 64);
            File.WriteAllText(Path.Combine(plugin, $"{app}.lua"),
                $"addappid({app})\naddappid({depot}, 1, \"{currentKey}\")\n");
            var steam = new SteamService(new SettingsService(root.FullName) { SteamPathOverride = root.FullName },
                new LuaToolsGui.Platform.LinuxPlatformService());
            var downloader = new DepotDownloaderService(new GithubProxy(), steam, new AuthService(),
                new CacheService(root.FullName),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<DepotDownloaderService>.Instance);
            var older = new LuaContents(app, [new(depot, savedKey, "23", null, null),
                new(2406772, savedKey, "24", null, null)], new Dictionary<long, string>(),
                new Dictionary<long, string>(), []);

            Assert.Equal(currentKey, downloader.ResolveKeys(app)[depot]);
            Assert.Equal(savedKey, downloader.ResolveKeys(app, older)[depot]);
            Assert.Equal(savedKey, downloader.ResolveKeys(app, older)[2406772]);
            Assert.Equal(currentKey, downloader.ResolveKeys(app, older with { BaseAppId = app + 1 })[depot]);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void LiveMatchingAStoredVariant_IsThatVariant() =>
        Assert.Equal("aaa", BuildsViewModel.ResolveActiveHash("aaa", Stored, editBase: null));

    /// <summary>The regression: an edit in progress must keep its own row active.</summary>
    [Fact]
    public void LiveMatchingNothing_ResolvesToTheVariantBeingEdited() =>
        Assert.Equal("aaa", BuildsViewModel.ResolveActiveHash("edited", Stored, editBase: "aaa"));

    /// <summary>No base to fall back on, no row matches, which is the honest answer. Must not throw.</summary>
    [Fact]
    public void LiveMatchingNothing_WithNoEditBase_LeavesNothingActive()
    {
        string? resolved = BuildsViewModel.ResolveActiveHash("edited", Stored, editBase: null);

        Assert.Equal("edited", resolved);
        Assert.DoesNotContain(Stored, v => v.Hash == resolved);
    }

    /// <summary>A base pointing at a variant that's since been deleted is stale, not a selection.</summary>
    [Fact]
    public void LiveMatchingNothing_WithAStaleEditBase_LeavesNothingActive() =>
        Assert.Equal("edited", BuildsViewModel.ResolveActiveHash("edited", Stored, editBase: "gone"));

    [Fact]
    public void NoLiveFile_IsNull() =>
        Assert.Null(BuildsViewModel.ResolveActiveHash(null, Stored, editBase: "aaa"));

    /// <summary>An edit base left over from a finished edit must not override an exact match.</summary>
    [Fact]
    public void AStaleEditBase_DoesNotOverrideAnExactLiveMatch() =>
        Assert.Equal("bbb", BuildsViewModel.ResolveActiveHash("bbb", Stored, editBase: "aaa"));
}
