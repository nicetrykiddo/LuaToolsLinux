using System.Globalization;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace LuaToolsGui.Services;

internal static class NativeSteamOperations
{
    internal enum Operation { OpenLibrary, OpenDownloads, OpenGameProperties, OpenInstallDialog }
    internal enum InstallRoute { SteamDialog, SlsApi, DownloadDepots }

    internal sealed record SlsOptions(bool ApiEnabled, IReadOnlyDictionary<long, ulong> ManifestIds)
    {
        internal bool Matches(IReadOnlyDictionary<long, string> pins) => pins.All(pin =>
            ManifestIds.TryGetValue(pin.Key, out ulong configured) &&
            ulong.TryParse(pin.Value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong selected) &&
            selected != 0 && selected == configured);
    }

    internal static InstallRoute SelectInstallRoute(IReadOnlyDictionary<long, string> pins,
        SlsOptions? options, bool hasApiSession)
    {
        bool useApi = hasApiSession && options?.ApiEnabled == true;
        if (pins.Count != 0 && (!useApi || options?.Matches(pins) != true))
            return InstallRoute.DownloadDepots;
        return useApi ? InstallRoute.SlsApi : InstallRoute.SteamDialog;
    }

    internal static string? Url(Operation operation, long appId = 0)
    {
        if (operation == Operation.OpenDownloads)
            return "steam://open/downloads";
        if (appId is <= 0 or > uint.MaxValue) return null;
        return operation switch
        {
            Operation.OpenLibrary => $"steam://nav/games/details/{appId}",
            Operation.OpenGameProperties => $"steam://gameproperties/{appId}",
            Operation.OpenInstallDialog => $"steam://install/{appId}",
            _ => null,
        };
    }

    internal static SlsOptions? ReadSlsOptions(string path)
    {
        try
        {
            using var reader = File.OpenText(path);
            var yaml = new YamlStream();
            yaml.Load(reader);
            if (yaml.Documents.Count != 1 || yaml.Documents[0].RootNode is not YamlMappingNode root)
                return null;

            bool apiEnabled = root.Children.TryGetValue(new YamlScalarNode("API"), out var api) &&
                api is YamlScalarNode flag && flag.Value?.ToLowerInvariant() is "yes" or "true" or "on";
            var manifests = new Dictionary<long, ulong>();
            if (root.Children.TryGetValue(new YamlScalarNode("ManifestIds"), out var configured) &&
                configured is not YamlScalarNode { Value: null or "" })
            {
                if (configured is not YamlMappingNode manifestIds) return null;
                foreach (var pair in manifestIds.Children)
                {
                    if (pair.Key is not YamlScalarNode depot || pair.Value is not YamlScalarNode manifest ||
                        !long.TryParse(depot.Value, NumberStyles.None, CultureInfo.InvariantCulture, out long id) ||
                        id is <= 0 or > uint.MaxValue ||
                        depot.Value != id.ToString(CultureInfo.InvariantCulture) ||
                        !ulong.TryParse(manifest.Value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong gid) ||
                        gid == 0 || manifest.Value != gid.ToString(CultureInfo.InvariantCulture) ||
                        !manifests.TryAdd(id, gid))
                        return null;
                }
            }
            return new SlsOptions(apiEnabled, manifests);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or YamlException)
        {
            return null;
        }
    }
}
