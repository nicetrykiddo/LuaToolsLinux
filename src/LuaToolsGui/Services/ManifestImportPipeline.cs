using LuaToolsGui.Models;
using LuaToolsGui.Services.Downloads;

namespace LuaToolsGui.Services;

internal static class ManifestImportPipeline
{
    internal static JobResult Describe(InstallResult result)
    {
        if (result.Error is { } error) return new(false, error);
        if (result.AnyFailed)
            return new(false, string.Format(Resources.Strings.Add_Status_InstallFailed, result.Failed.Count));
        if (!result.LuaInstalled && result.ManifestCount == 0)
            return new(false, "The bundle contains no Lua or depot manifests to import.");

        string manifests = result.ManifestCount == 1 ? "1 depot manifest" : $"{result.ManifestCount} depot manifests";
        return (result.LuaInstalled, result.ManifestCount) switch
        {
            (true, 0) => new(true, "Lua imported."),
            (true, _) => new(true, $"Lua and {manifests} imported."),
            _ => new(true, $"Imported {manifests}. To add the game in LuaTools, import its Lua file.")
        };
    }

    internal static Task<DownloadedFile> DownloadAsync(
        LuaToolsApiClient api, HubcapService hubcap, SettingsService settings, long appId,
        string source, string? gameName, bool needsKey, IProgress<DownloadProgress> progress,
        CancellationToken cancellationToken) => needsKey
            ? hubcap.DownloadManifestAsync(appId.ToString(), settings.HubcapApiKey ?? "", progress, cancellationToken)
            : api.DownloadManifestAsync(appId.ToString(), source, gameName, progress, cancellationToken);

    internal static InstallResult Import(LuaInstaller installer, DownloadedFile file,
        long appId, bool allowOverwrite, string? source = null)
    {
        if (!allowOverwrite && installer.ReadInstalledLua(appId) is not null)
            return InstallResult.Fail(
                "This game already has a Lua file. Use Versions or import a reviewed replacement.");

        return ManifestJobFactory.IsZip(file.FilePath)
            ? installer.InstallZip(file.FilePath, appId, source: source,
                allowLuaOverwrite: allowOverwrite)
            : installer.InstallDownloadedLua(file, appId, source: source,
                allowOverwrite: allowOverwrite);
    }
}
