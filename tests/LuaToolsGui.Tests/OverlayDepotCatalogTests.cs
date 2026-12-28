using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class OverlayDepotCatalogTests
{
    private static readonly LuaContents Lua = new(
        960990,
        [new LuaEntry(960991, new string('a', 64), null, null, null)],
        new Dictionary<long, string>(),
        new Dictionary<long, string>(),
        []);

    private static readonly AppDepotInfo Info = new(
        960990,
        [
            new ContentDepot(960991, 43_000_000_000, null, false, "windows", null, "123456"),
            new ContentDepot(960992, 1000, null, false, "windows", "french", "234567")
        ],
        [], []);

    [Fact]
    public void UsesLatestPublicManifestWhenLuaIsNotPinned()
    {
        var selected = OverlayDepotCatalog.ValidateSelection(Lua, Info, [960991]);
        Assert.NotNull(selected);
        var depot = Assert.Single(selected);
        Assert.Equal(960991, depot.DepotId);
        Assert.Equal("123456", depot.ManifestId);
        Assert.Equal(43_000_000_000, depot.Size);
    }

    [Fact]
    public void RejectsDepotsWithoutKeysAndDuplicateSelections()
    {
        Assert.Null(OverlayDepotCatalog.ValidateSelection(Lua, Info, [960992]));
        Assert.Null(OverlayDepotCatalog.ValidateSelection(Lua, Info, [960991, 960991]));
        Assert.Null(OverlayDepotCatalog.ValidateSelection(Lua, Info, []));
    }

    [Fact]
    public void KeepsExplicitBuildPinInsteadOfSilentlyDownloadingAnotherVersion()
    {
        var pinned = Lua with { ActivePins = new Dictionary<long, string> { [960991] = "789" } };
        Assert.Equal("789", Assert.Single(
            OverlayDepotCatalog.ValidateSelection(pinned, Info, [960991])!).ManifestId);
    }

    [Fact]
    public void DisabledDepotCannotBeQueuedEvenIfItHasAKey()
    {
        var game = Lua with
        {
            DisabledEntries = [new LuaEntry(960992, new string('b', 64), null, null, null)]
        };
        Assert.Null(OverlayDepotCatalog.ValidateSelection(game, Info, [960992]));
        Assert.NotNull(OverlayDepotCatalog.ValidateSelection(game, Info, [960991]));
    }

    [Fact]
    public void MalformedManifestIsNotSentToTheDownloadWorker()
    {
        var info = Info with
        {
            Depots = [new ContentDepot(960991, 1000, null, false, "windows", null, "bogus")]
        };
        Assert.Null(OverlayDepotCatalog.ValidateSelection(Lua, info, [960991]));
    }

    [Fact]
    public void CompletedDepotHandoffIpcRequiresValidAppAndHistoryId()
    {
        Assert.True(DesktopQueueBridge.Valid(new("import-depot", new string('a', 32),
            AppId: 960990)));
        Assert.False(DesktopQueueBridge.Valid(new("import-depot", "../../downloads",
            AppId: 960990)));
        Assert.False(DesktopQueueBridge.Valid(new("import-depot", new string('a', 32),
            AppId: 0)));
    }

    [Fact]
    public void DepotBridgeAcceptsOnlyBoundedValidSelections()
    {
        Assert.True(DesktopQueueBridge.Valid(new("queue-depot", "", AppId: 960990,
            DepotIds: [960991])));
        Assert.False(DesktopQueueBridge.Valid(new("queue-depot", "", AppId: 960990,
            DepotIds: [960991, 960991])));
        Assert.False(DesktopQueueBridge.Valid(new("queue-depot", "", AppId: 960990,
            DepotIds: [])));
    }
}
