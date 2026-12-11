namespace LuaToolsGui.Services;

internal static class LuaToolsCleanup
{
    internal static string Remove(long appId, SteamService steam, LuaVault vault,
        CacheService? cache = null, string? configOverride = null)
    {
        if (appId is <= 0 or > uint.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(appId));
        if (new SteamLibraryService(steam).EnumerateTracked().Any(game =>
            game.AppId == appId && game.State is (SteamLibraryService.InstallState.Downloading
                or SteamLibraryService.InstallState.Staging)))
            throw new IOException("Steam is downloading or staging this game. Finish or cancel the Steam download before removing LuaTools data.");
        string directory = steam.StPlugInDir
            ?? throw new IOException("Steam's Lua folder was not found.");
        string activeLua = Path.Combine(directory, appId + ".lua");
        bool hasLua = File.Exists(activeLua);
        bool hasBuilds = vault.HasVariants(appId);
        string config = configOverride ?? SlsManifestPinSync.ConfigPath;
        if (File.Exists(config) && (steam.HasSlsSteam || configOverride is not null))
        {
            SlsGameRegistration.UnregisterFile(config, appId);
        }
        if (hasLua) File.Delete(activeLua);
        vault.ClearApp(appId);
        cache?.RemoveLoadedAppId(appId);
        return hasLua || hasBuilds
            ? "Removed LuaTools Lua and saved builds. Steam game files were kept. Restart Steam to refresh Library."
            : "No LuaTools Lua or saved builds remain. Steam game files were not changed.";
    }
}
