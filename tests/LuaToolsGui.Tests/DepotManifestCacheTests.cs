using System.IO.Compression;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class DepotManifestCacheTests
{
    // A zero-length payload section followed by metadata for depot 101 and manifest 999.
    private static readonly byte[] Payload =
        [0xD0, 0x17, 0xF6, 0x71, 0, 0, 0, 0, 0xBE, 0x12, 0x48, 0x1F, 5, 0, 0, 0, 8, 101, 16, 0xE7, 0x07];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FetchValidatesRawAndWrappedManifestsBeforeChangingTheCache(bool wrapped)
    {
        string cache = Directory.CreateTempSubdirectory("luatools-fetch-test-").FullName;
        try
        {
            string wrong = Path.Combine(cache, "102_999.manifest");
            await File.WriteAllTextAsync(wrong, "existing invalid data");
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                DepotManifestCache.FetchAsync(102, "999", cache, StagePayload, CancellationToken.None));
            Assert.Equal("existing invalid data", await File.ReadAllTextAsync(wrong));

            string dest = Path.Combine(cache, "101_999.manifest");
            await File.WriteAllTextAsync(dest, "existing invalid data");
            Assert.Equal(dest, await DepotManifestCache.FetchAsync(101, "999", cache,
                StagePayload, CancellationToken.None));
            Assert.Equal(Payload, await File.ReadAllBytesAsync(dest));
            Assert.Equal(dest, await DepotManifestCache.FetchAsync(101, "999", cache, (_, _) =>
                throw new InvalidOperationException("A valid cache hit must skip the download."), CancellationToken.None));

            async Task<DownloadedFile> StagePayload(string stage, CancellationToken ct)
            {
                // The actual downloader supplies the requested, canonical filename.
                string path = Path.Combine(stage, "101_999.manifest");
                if (!wrapped) await File.WriteAllBytesAsync(path, Payload, ct);
                else
                {
                    using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
                    using var entry = zip.CreateEntry("z").Open();
                    await entry.WriteAsync(Payload, ct);
                }
                return new DownloadedFile(path, Path.GetFileName(path));
            }
        }
        finally { Directory.Delete(cache, recursive: true); }
    }

    [Fact]
    public void OverlayFetchOnlyOffersInstalledVersionsOrExistingLocalCopies()
    {
        var game = new StandaloneOverlay.GameState(100, "Game", true, null, false, [], [],
            "Installed", 0, 0);
        var depot = new StandaloneOverlay.DepotState(101, "998", "999", "Pinned", "999", "Missing");
        Assert.False(OverlayManifestFetch.NeedsFetch(game, depot));
        Assert.True(OverlayManifestFetch.NeedsFetch(game, depot with { HasLegacyCopy = true }));
        Assert.True(OverlayManifestFetch.NeedsFetch(game, depot with { InstalledManifest = "999" }));
        Assert.False(OverlayManifestFetch.NeedsFetch(game with { SteamInstallState = "Downloading" },
            depot with { InstalledManifest = "999" }));
        Assert.False(OverlayManifestFetch.NeedsFetch(game, depot with { CacheState = "Valid", HasLegacyCopy = true }));
    }
}
