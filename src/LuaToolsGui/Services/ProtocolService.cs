using System.IO;
using System.Text;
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
            "add" or "builds" or "depot-download" or "downloads" or "settings" or "saves" or "mode" or "plugin" or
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

    // Keep plain launcher clicks independent from queued game links.
    internal static void RequestActivation(string? directory = null)
    {
        try
        {
            string root = directory ?? AppPaths.DataDir;
            Directory.CreateDirectory(root);
            using var signal = File.Open(Path.Combine(root, "activate.tmp"), FileMode.CreateNew);
        }
        catch (IOException) { } // Repeated clicks can share a pending request.
        catch (UnauthorizedAccessException) { }
    }

    internal static bool TakeActivation(string? directory = null)
    {
        string path = Path.Combine(directory ?? AppPaths.DataDir, "activate.tmp");
        try
        {
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    // One fixed pending file loses launches when two Steam links arrive before the UI polls.
    // Publish each URL atomically with a unique, sortable name instead.
    public static void WritePending(string url) => WritePending(url, null);

    internal static void WritePending(string url, string? directory)
    {
        if (url.Length > 8192 || Encoding.UTF8.GetByteCount(url) > 8192 ||
            Parse(url).Action is null) return;
        try
        {
            string root = directory ?? AppPaths.DataDir;
            string queued = Path.Combine(root, "protocol-queue");
            Directory.CreateDirectory(queued);
            string name = DateTime.UtcNow.Ticks.ToString("D19", System.Globalization.CultureInfo.InvariantCulture)
                + "-" + Guid.NewGuid().ToString("N") + ".url";
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(url.Trim()));
            SafeFiles.WriteReplace(stream, Path.Combine(queued, name), 8192);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { Console.Error.WriteLine("Could not queue LuaTools link: " + ex.Message); }
    }

    public static string? TryReadPending() => TryReadPending(null);

    internal static string? TryReadPending(string? directory)
    {
        string root = directory ?? AppPaths.DataDir;
        // Consume legacy single-file requests left by previous installed versions.
        string legacy = directory is null ? PendingFile : Path.Combine(root, "protocol_url.tmp");
        try
        {
            if (File.Exists(legacy))
            {
                string oldUrl = File.ReadAllText(legacy).Trim();
                File.Delete(legacy);
                if (oldUrl.Length != 0) return oldUrl;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        string queued = Path.Combine(root, "protocol-queue");
        try
        {
            if (!Directory.Exists(queued)) return null;
            foreach (string file in Directory.EnumerateFiles(queued, "*.url")
                         .OrderBy(Path.GetFileName, StringComparer.Ordinal))
            {
                try
                {
                    string url = File.ReadAllText(file).Trim();
                    File.Delete(file);
                    if (url.Length != 0) return url;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { /* Another process may be reading it; retry at the next poll. */ }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }
}
