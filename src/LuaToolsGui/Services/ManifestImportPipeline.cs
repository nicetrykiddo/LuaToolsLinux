using LuaToolsGui.Services.Downloads;

namespace LuaToolsGui.Services;

internal static class ManifestImportPipeline
{
    internal static InstallResult Import(LuaInstaller installer, string stagedFile,
        long appId, bool allowOverwrite, string? source = null)
    {
        if (!allowOverwrite && installer.ReadInstalledLua(appId) is not null)
            return InstallResult.Fail(
                "This game already has a Lua file. Use Versions or import a reviewed replacement.");

        return ManifestJobFactory.IsZip(stagedFile)
            ? installer.InstallZip(stagedFile, appId, source: source,
                allowLuaOverwrite: allowOverwrite)
            : installer.InstallLua(stagedFile, appId, source: source,
                allowOverwrite: allowOverwrite);
    }
}
