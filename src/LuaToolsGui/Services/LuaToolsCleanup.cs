namespace LuaToolsGui.Services;

internal static class LuaToolsCleanup
{
    internal static string Remove(long appId, SteamService steam, LuaVault vault,
        CacheService? cache = null)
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
        if (hasLua) File.Delete(activeLua);
        vault.ClearApp(appId);
        cache?.RemoveLoadedAppId(appId);
        bool unregistered = false;
        if (OperatingSystem.IsLinux() && steam.HasSlsSteam)
        {
            try
            {
                bool depotsRemoved = SlsNativeDepotIntegration.Remove(appId);
                unregistered = SlsAppRegistration.UnregisterManaged(appId) || depotsRemoved;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return "LuaTools Lua and saved builds were removed, but SLSsteam Library " +
                    "cleanup failed: " + ex.Message + ". Check config.yaml before restarting Steam.";
            }
        }
        string restart = unregistered
            ? " LuaTools-managed SLSsteam app/depot entries were removed. Restart Steam to refresh the Library."
            : " Existing Steam installs and external SLSsteam registrations were left untouched.";
        return hasLua || hasBuilds || unregistered
            ? "Removed LuaTools Lua and saved builds. Steam game files were kept." + restart
            : "No LuaTools Lua or saved builds remain. Steam game files were not changed." + restart;
    }
}
