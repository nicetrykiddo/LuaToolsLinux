using LuaToolsGui.Models;
using LuaToolsGui.Platform;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Downloads;
using LuaToolsGui.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class FixesViewModelTests
{
    [Fact]
    public async Task InitialListingIsSharedAndOnlyTheLatestGameOpens()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var listings = new TaskCompletionSource<DenuvoListingsResponse?>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new List<string>();
            int requests = 0;
            var view = CreateView(root, () =>
            {
                requests++;
                return listings.Task;
            }, appId =>
            {
                entered.Add(appId);
                return Task.FromResult<DenuvoFixesResponse?>(new());
            });

            Task load = view.LoadAsync();
            Task first = view.OpenForAppIdAsync(101);
            Task second = view.OpenForAppIdAsync(202);
            Assert.Equal(1, requests);
            listings.SetResult(new DenuvoListingsResponse
            {
                Games = [new() { AppId = "101", Name = "First" }, new() { AppId = "202", Name = "Second" }]
            });

            await Task.WhenAll(load, first, second);
            Assert.Equal(new[] { "202" }, entered);
            Assert.Equal("202", view.SelectedGame?.AppId);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task OpeningAnotherGameClearsThePreviousGameRevertConfirmation()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var view = CreateView(root,
                () => Task.FromResult<DenuvoListingsResponse?>(new()),
                appId => Task.FromResult<DenuvoFixesResponse?>(new()
                {
                    Fixes = [new() { Id = appId, HasFix = true }]
                }));

            var first = new FixGameCardVm(new() { AppId = "101", Name = "First" });
            var second = new FixGameCardVm(new() { AppId = "202", Name = "Second" });
            await view.OpenGameCommand.ExecuteAsync(first);
            var oldFix = Assert.Single(view.Fixes);
            oldFix.IsApplied = true;
            view.RevertFixCommand.Execute(oldFix);
            Assert.True(view.IsConfirmingRevert);

            await view.OpenGameCommand.ExecuteAsync(second);
            Assert.False(view.IsConfirmingRevert);
            view.RevertFixCommand.Execute(oldFix);
            Assert.False(view.IsConfirmingRevert);
            await view.ConfirmRevertCommand.ExecuteAsync(null);
            Assert.Equal("202", Assert.Single(view.Fixes).Id);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void ReopenedFixRestoresBothDownloadSlotsAndUpdatesButtonsWhenTheyFinish()
    {
        var fix = new FixItemVm(new() { Id = "7", HasFix = true, HasManifest = true })
        {
            GameInstalled = true
        };
        var manifest = MakeItem(DownloadKind.DenuvoManifest, "manifest");
        var patch = MakeItem(DownloadKind.DenuvoFix, "fix");

        FixesViewModel.RestoreFixDownloads(101, [fix], [manifest, patch]);
        Assert.Same(manifest, fix.ManifestItem);
        Assert.Same(patch, fix.FixItem);
        Assert.False(fix.CanDownloadManifest);
        Assert.False(fix.CanDownloadFix);

        manifest.Status = DownloadStatus.Failed;
        patch.Status = DownloadStatus.Completed;
        FixesViewModel.RestoreFixDownloads(101, [fix], [manifest, patch]);
        Assert.Null(fix.ManifestItem);
        Assert.Null(fix.FixItem);
        Assert.True(fix.CanDownloadManifest);
        Assert.True(fix.IsApplied);
        Assert.False(fix.CanDownloadFix);
    }

    private static DownloadItem MakeItem(DownloadKind kind, string slot) => new(new DownloadJob(kind,
        ManifestJobFactory.DenuvoJobKey(101, "7", slot), 101, "", "", null,
        (_, _, _) => throw new InvalidOperationException(), (_, _, _) => throw new InvalidOperationException()));

    private static FixesViewModel CreateView(DirectoryInfo root,
        Func<Task<DenuvoListingsResponse?>> listings, Func<string, Task<DenuvoFixesResponse?>> details)
    {
        var settings = new SettingsService(root.FullName) { SteamPathOverride = root.FullName };
        var steam = new SteamService(settings, new LinuxPlatformService());
        return new FixesViewModel(null!, new AuthService(), new CoverCache(), new ToastService(), settings,
            new DownloadQueue(new CacheService(root.FullName), NullLogger<DownloadQueue>.Instance),
            null!, new SteamLibraryService(steam), steam)
        {
            FetchListingsAsync = listings,
            FetchFixesAsync = details
        };
    }
}
