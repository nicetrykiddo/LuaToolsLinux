using System.IO;
using LuaToolsGui.Platform;

namespace LuaToolsGui.Services;

public static class ProtocolService
{
    private const string ProtocolName = "luatools";

    private static readonly string PendingFile = Path.Combine(
        global::LuaToolsGui.Services.AppPaths.ConfigRoot,
        "LuaToolsGui", "protocol_url.tmp");

    public static void Register()
    {
        try
        {
            string exePath = Environment.ProcessPath ?? "";
            // A framework-dependent dev launch has ProcessPath=dotnet. Registering that by itself
            // would replace a working desktop protocol association with an unusable command.
            if (Path.GetFileName(exePath).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return;
            new LinuxPlatformService().RegisterProtocol(ProtocolName, exePath);
        }
        catch { }
    }

    public static (string? Action, long? AppId, bool Silent) Parse(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return (null, null, false);
        Uri uri;
        try { uri = new Uri(url); }
        catch { return (null, null, false); }

        if (!uri.Scheme.Equals(ProtocolName, StringComparison.OrdinalIgnoreCase))
            return (null, null, false);

        string action = uri.Authority.ToLowerInvariant();
        if (action is not ("game" or "install" or "manage" or "fix" or
            "add" or "builds" or "downloads" or "settings" or "saves" or "mode" or "plugin" or
            "launch-options"))
            return (null, null, false);

        string id = uri.AbsolutePath.TrimStart('/');

        bool silent = false;
        if (action == "install" && id.StartsWith("silent/", StringComparison.OrdinalIgnoreCase))
        {
            silent = true;
            id = id["silent/".Length..];
        }

        if (!long.TryParse(id, out long appId)) return (null, null, false);

        return (action, appId, silent);
    }

    public static void WritePending(string url)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PendingFile)!);
            File.WriteAllText(PendingFile, url);
        }
        catch { }
    }

    public static string? TryReadPending()
    {
        try
        {
            if (File.Exists(PendingFile))
            {
                string url = File.ReadAllText(PendingFile).Trim();
                File.Delete(PendingFile);
                return string.IsNullOrEmpty(url) ? null : url;
            }
        }
        catch { }
        return null;
    }
}
