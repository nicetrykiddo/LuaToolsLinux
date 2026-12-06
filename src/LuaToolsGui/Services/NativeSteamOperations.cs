namespace LuaToolsGui.Services;

/// <summary>
/// Steam-owned install and removal commands. Uses the registered steam://
/// protocol rather than launching a third-party CLI or modifying Steam files.
/// These requests open Steam's standard confirmation flow: accepting a request
/// is NOT evidence that a download finished or that the account owns the app.
/// </summary>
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
