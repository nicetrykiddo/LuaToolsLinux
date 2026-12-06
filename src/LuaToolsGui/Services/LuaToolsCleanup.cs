namespace LuaToolsGui.Services;

internal static class LuaToolsCleanup
{
    internal static string Remove(long appId, SteamService steam, LuaVault vault,
        CacheService? cache = null, string? configOverride = null)
    {
        if (appId is <= 0 or > uint.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(appId));
        string directory = steam.StPlugInDir
            ?? throw new IOException("Steam's Lua folder was not found.");
        string activeLua = Path.Combine(directory, appId + ".lua");
        bool hasLua = File.Exists(activeLua);
        bool hasBuilds = vault.HasVariants(appId);
        string config = configOverride ?? SlsManifestPinSync.ConfigPath;
        if (File.Exists(config) && (steam.HasSlsSteam || configOverride is not null))
        {
            SlsManifestPinSync.UpdateConfig(config, appId, new Dictionary<long, ulong>());
            SlsGameRegistration.UnregisterFile(config, appId);
        }
        if (hasLua) File.Delete(activeLua);
        vault.ClearApp(appId);
        cache?.RemoveLoadedAppId(appId);
        if (configOverride is null && steam.HasSlsSteam &&
            SteamSessionPreflight.Inspect() == SteamSessionPreflight.HookState.Loaded)
        {
            try { SlsSteamPipe.Send("reloadlua"); }
            catch (IOException) { }
        }
        return hasLua || hasBuilds
            ? "Removed LuaTools Lua and saved builds. Steam game files were kept. Restart Steam to refresh Library."
            : "No LuaTools Lua or saved builds remain. Steam game files were not changed.";
    }
}
