using System.IO;

namespace LuaToolsGui.Services;

/// <summary>
/// Ask Steam to install a game, then observe its real appmanifest. Never forge Steam
/// metadata or report the game installed merely because the request was sent.
/// </summary>
public sealed class SteamInstallCoordinator(SteamService steam, SteamLibraryService library)
{
    internal sealed record Result(bool Acknowledged, bool AlreadyInstalled, string Message, string? Destination);

    internal async Task<Result> StartAsync(long appId,
        IReadOnlyDictionary<long, string>? manifestPins = null, CancellationToken ct = default)
    {
        if (appId is <= 0 or > uint.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(appId));
        if (!steam.IsValid)
            return new(false, false, "Steam could not be found. Configure its location in Settings.", null);

        manifestPins ??= new Dictionary<long, string>();
        var beforeGame = ReadGame();
        // Steam sometimes writes a fully-installed appmanifest after downloading
        // zero depots. That is NOT evidence that any game files were installed.
        string? emptyInstall = SteamContentHealth.Diagnose(steam.EffectivePath, appId);
        if (beforeGame?.State == SteamLibraryService.InstallState.Installed &&
            emptyInstall is not null && beforeGame.InstalledDepots.Count == 0)
            return new(false, false, emptyInstall, beforeGame.InstallDir);

        // Repair imports made by older LuaTools releases before asking Steam to
        // install. Steam must reload the config before its native planner sees
        // new app licenses, depot IDs, keys and selected manifest versions.
        if (OperatingSystem.IsLinux() && steam.HasSlsSteam &&
            steam.StPlugInDir is { } installedLuaDirectory &&
            File.Exists(Path.Combine(installedLuaDirectory, appId + ".lua")))
        {
            try
            {
                string path = Path.Combine(installedLuaDirectory, appId + ".lua");
                LuaContents? lua = LuaFileParser.Parse(path, appId);
                if (lua is null || lua.BaseAppId != appId)
                    return new(false, false, "The active game Lua is unreadable. Re-import it before installing.", null);
                bool prepared = SlsNativeDepotIntegration.SyncManagedApp(appId, lua);
                if (prepared && SteamService.IsSteamRunning())
                    return new(false, false,
                        "LuaTools repaired the SLSsteam app/depot configuration. " +
                        "Fully restart Steam through SLSsteam, then use Steam's Install button. " +
                        "No download request was sent.", null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return new(false, false,
                    "Could not prepare the native Steam depot configuration: " + ex.Message, null);
            }
        }

        if (beforeGame?.State == SteamLibraryService.InstallState.Installed)
        {
            bool wrongBuild = manifestPins.Any(pin =>
                beforeGame.InstalledDepots.GetValueOrDefault(pin.Key) != pin.Value);
            return new(!wrongBuild, !wrongBuild,
                wrongBuild ? "Steam has a different build installed. Apply the right build or use advanced depot downloads."
                           : "Steam already reports this game as installed.",
                beforeGame.InstallDir);
        }

        if (!SteamService.IsSteamRunning())
        {
            if (!await Task.Run(steam.StartSteam, ct))
                return new(false, false, "Steam could not be launched. Try starting it from the desktop menu.", null);
            for (int i = 0; i < 40 && !SteamService.IsSteamRunning(); i++)
                await Task.Delay(500, ct);
            if (!SteamService.IsSteamRunning())
                return new(false, false, "Steam never started. No installation was attempted.", null);
        }

        // A Lua-injected game needs the hook inside the actual Steam content
        // client. A plain steam://install on an unhooked client may show an
        // install dialog but then mount zero depots. Do not treat that as success.
        if (OperatingSystem.IsLinux() && steam.StPlugInDir is { } luaDir &&
            File.Exists(Path.Combine(luaDir, appId + ".lua")))
        {
            var state = SteamSessionPreflight.Inspect();
            if (state != SteamSessionPreflight.HookState.Loaded)
                return new(false, false,
                    SteamSessionPreflight.Explain(state) ??
                    "The Steam content-client hook could not be verified. Check " +
                    "luatools-linux --doctor and ~/.SLSsteam.log before retrying. " +
                    "No install request was sent.", beforeGame?.InstallDir);
        }

        var options = NativeSteamOperations.ReadSlsOptions(SlsConfig.ConfigPath);
        bool slsLoaded = NativeSlsInstallation.Find() is { } sls &&
            SteamSessionPreflight.Inspect(expectedModulePath: sls.ModulePath) ==
                SteamSessionPreflight.HookState.Loaded;
        bool apiReady = options?.ApiEnabled == true && slsLoaded &&
            File.Exists(SlsSteamPipe.DefaultPath);
        var route = NativeSteamOperations.SelectInstallRoute(manifestPins, options, apiReady);
        if (route == NativeSteamOperations.InstallRoute.DownloadDepots)
            return new(false, false,
                "This build pins depot manifests that don't match the active SLSsteam configuration. Apply the matching build/settings first, or use Advanced → Download depots.",
                beforeGame?.InstallDir);

        // When there are several libraries, Steam's install dialog lets users choose their
        // own drive. The SLSsteam API only takes a numeric index; index zero isn't always
        // the user's preferred library. For a single library it needs no extra clicks.
        bool useApi = route == NativeSteamOperations.InstallRoute.SlsApi &&
            (manifestPins.Count != 0 || library.GetAvailableLibraryRoots().Count <= 1);
        if (manifestPins.Count != 0 && !useApi)
            return new(false, false, "Pinned builds require the active SLSsteam API. No Steam install was started.", null);

        long before = beforeGame?.BytesDownloaded ?? 0;
        try
        {
            var outcome = await SteamInstallRequestProbe.ExecuteAsync(
                () =>
                {
                    ct.ThrowIfCancellationRequested();
                    if (useApi)
                    {
                        if (manifestPins.Count != 0 &&
                            NativeSteamOperations.ReadSlsOptions(SlsConfig.ConfigPath)?.Matches(manifestPins) != true)
                            throw new IOException("The SLSsteam pinned manifests changed before the install request.");
                        SlsSteamPipe.Send($"install|{appId}|0");
                    }
                    else
                    {
                        string uri = NativeSteamOperations.Url(
                            NativeSteamOperations.Operation.OpenInstallDialog, appId)!;
                        SteamService.OpenUrl(uri);
                    }
                },
                () =>
                {
                    var game = ReadGame();
                    return (game?.State ?? SteamLibraryService.InstallState.NotStarted,
                        game?.BytesDownloaded ?? 0);
                },
                before, ct, isSteamRunning: SteamService.IsSteamRunning,
                retry: useApi);
            var tracked = ReadGame();
            // The appmanifest can say Installed after a no-op zero-depot update.
            // Recheck the *new* content log here, not only before sending the
            // request. Otherwise a failed install is shown as successful.
            string? zeroDepotFailure = outcome == SteamInstallRequestProbe.Outcome.AlreadyInstalled &&
                tracked?.InstalledDepots.Count == 0
                ? SteamContentHealth.Diagnose(steam.EffectivePath, appId)
                : null;
            return InterpretOutcome(outcome, tracked, useApi, zeroDepotFailure);
        }
        catch (IOException ex)
        {
            return new(false, false, "Could not request Steam installation: " + ex.Message,
                ReadGame()?.InstallDir);
        }

        SteamLibraryService.TrackedGame? ReadGame() =>
            library.EnumerateTracked().FirstOrDefault(game => game.AppId == appId);
    }

    internal static Result InterpretOutcome(SteamInstallRequestProbe.Outcome outcome,
        SteamLibraryService.TrackedGame? tracked, bool useApi, string? zeroDepotFailure)
    {
        if (outcome == SteamInstallRequestProbe.Outcome.AlreadyInstalled &&
            tracked?.InstalledDepots.Count == 0 && zeroDepotFailure is not null)
            return new(false, false, zeroDepotFailure, tracked.InstallDir);

        return outcome switch
        {
            SteamInstallRequestProbe.Outcome.DownloadStarted => new(true, false,
                "Steam acknowledged the installation. Steam Downloads will finish and verify the files.",
                tracked?.InstallDir),
            SteamInstallRequestProbe.Outcome.AlreadyInstalled => new(true, true,
                "Steam reports the game installed.", tracked?.InstallDir),
            SteamInstallRequestProbe.Outcome.SteamExited => new(false, false,
                "Steam exited before acknowledging the install request.", tracked?.InstallDir),
            _ => new(false, false, useApi
                ? "Steam did not report an install after the SLSsteam request. Check Steam Downloads."
                : "Confirm the Steam installation dialog, then retry if Steam has not started downloading.",
                tracked?.InstallDir),
        };
    }
}
