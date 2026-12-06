namespace LuaToolsGui.Services;

internal static class NativeSteamOperations
{
    internal enum Operation { Install, Uninstall, OpenLibrary, OpenDownloads }

    internal static string? Url(Operation operation, long appId = 0)
    {
        if (operation == Operation.OpenDownloads)
            return "steam://open/downloads";
        if (appId is <= 0 or > uint.MaxValue) return null;
        return operation switch
        {
            Operation.Install => $"steam://install/{appId}",
            Operation.Uninstall => $"steam://uninstall/{appId}",
            Operation.OpenLibrary => $"steam://nav/games/details/{appId}",
            _ => null
        };
    }

    internal static bool MayUninstall(SteamLibraryService.InstallState state) =>
        state is SteamLibraryService.InstallState.Installed or
            SteamLibraryService.InstallState.Downloading or
            SteamLibraryService.InstallState.Staging or
            SteamLibraryService.InstallState.Incomplete;

    internal const string InstallNote =
        "Requested installation in Steam. Check Steam Downloads; LuaTools has not verified a download or account license.";

    internal const string UninstallNote =
        "Opened Steam's uninstall confirmation. Steam controls removal; LuaTools has not deleted game files.";
}
