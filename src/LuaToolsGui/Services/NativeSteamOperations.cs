namespace LuaToolsGui.Services;

internal static class NativeSteamOperations
{
    internal enum Operation { OpenLibrary, OpenDownloads }

    internal static string? Url(Operation operation, long appId = 0)
    {
        if (operation == Operation.OpenDownloads)
            return "steam://open/downloads";
        if (appId is <= 0 or > uint.MaxValue) return null;
        return operation == Operation.OpenLibrary
            ? $"steam://nav/games/details/{appId}" : null;
    }
}
