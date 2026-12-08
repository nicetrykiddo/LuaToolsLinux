using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace LuaToolsGui.Services;

/// <summary>
/// Updates only a self-contained Linux tarball installed by scripts/install-portable.sh.
/// All other package types remain managed by their own updater/package manager.
/// </summary>
internal static class PortableReleaseUpdate
{
    internal static string RootPath => Path.Combine(
        Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg &&
        Path.IsPathFullyQualified(xdg)
            ? xdg : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local", "share"), "luatools-linux");

    internal static bool IsPortableInstall(string? executable, string? root = null)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(executable)) return false;
        try
        {
            return Path.GetFullPath(executable).Equals(
                Path.GetFullPath(Path.Combine(root ?? RootPath, "LuaTools")),
                StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        { return false; }
    }

    internal static Version? VersionFromTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        string version = tag.TrimStart('v', 'V').Split('-')[0];
        return Version.TryParse(version, out var parsed) ? parsed : null;
    }

    internal static bool ChecksumMatches(string checksum, string name, string archive)
    {
        string? expected = checksum.Replace("\r", "").Split('\n')
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length == 2 && parts[1].TrimStart('*') == name &&
                parts[0].Length == 64 && parts[0].All(Uri.IsHexDigit))
            .Select(parts => parts[0]).FirstOrDefault();
        if (expected is null || !File.Exists(archive)) return false;
        using var stream = File.OpenRead(archive);
        byte[] actual = SHA256.HashData(stream);
        return CryptographicOperations.FixedTimeEquals(actual, Convert.FromHexString(expected));
    }

    internal static async Task<string?> StageIfNewerAsync(GithubProxy github, Version? installed,
        CancellationToken ct = default, string channel = "Stable")
    {
        if (installed is null || !IsPortableInstall(Environment.ProcessPath) ||
            !File.Exists(Path.Combine(RootPath, "install-portable.sh"))) return null;
        const string repo = "nicetrykiddo/LuaToolsLinux";
        string api = channel == "Beta" ? "/releases?per_page=20" : "/releases/latest";
        using var response = await github.SendAsync(
            "https://api.github.com/repos/" + repo + api, ct);
        if (response is null || !response.IsSuccessStatusCode) return null;
        using var release = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
        JsonElement latestRelease = release.RootElement;
        if (channel == "Beta")
        {
            if (latestRelease.ValueKind != JsonValueKind.Array) return null;
            latestRelease = latestRelease.EnumerateArray()
                .Where(item => item.TryGetProperty("draft", out var draft) &&
                    draft.ValueKind == JsonValueKind.False)
                .Where(item => item.TryGetProperty("tag_name", out var tagName) &&
                    VersionFromTag(tagName.GetString()) is not null)
                .OrderByDescending(item => VersionFromTag(item.GetProperty("tag_name").GetString()))
                .FirstOrDefault();
            if (latestRelease.ValueKind != JsonValueKind.Object) return null;
        }
        string? tag = latestRelease.GetProperty("tag_name").GetString();
        if (VersionFromTag(tag) is not { } latest || latest <= installed ||
            !latestRelease.TryGetProperty("assets", out var assets)) return null;
        string filename = "LuaToolsLinux-linux-x64-" + tag + ".tar.gz";
        string? assetUrl = null, checksumUrl = null;
        foreach (var asset in assets.EnumerateArray())
        {
            if (!asset.TryGetProperty("name", out var name) ||
                !asset.TryGetProperty("browser_download_url", out var url)) continue;
            string? link = url.GetString();
            if (link is null || !link.StartsWith(
                "https://github.com/" + repo + "/releases/download/", StringComparison.Ordinal)) continue;
            if (name.GetString() == filename) assetUrl = link;
            if (name.GetString() == filename + ".sha256") checksumUrl = link;
        }
        if (assetUrl is null || checksumUrl is null) return null;
        string stageDir = Path.Combine(AppPaths.DataDir, "updates");
        Directory.CreateDirectory(stageDir);
        if (OperatingSystem.IsLinux())
            File.SetUnixFileMode(stageDir, UnixFileMode.UserRead | UnixFileMode.UserWrite |
                UnixFileMode.UserExecute);
        string namePrefix = Guid.NewGuid().ToString("N");
        string path = Path.Combine(stageDir, namePrefix + ".tar.gz");
        string digest = path + ".sha256";
        bool verified = false;
        try
        {
            await github.DownloadAsync(assetUrl, path, progress: null, ct);
            await github.DownloadAsync(checksumUrl, digest, progress: null, ct);
            string checksum = await File.ReadAllTextAsync(digest, ct);
            if (!ChecksumMatches(checksum, filename, path)) return null;
            verified = true;
            return path;
        }
        finally
        {
            if (!verified)
            {
                try { File.Delete(digest); } catch (IOException) { }
                try { File.Delete(path); } catch (IOException) { }
            }
        }
    }

    internal static bool LaunchInstaller(string archive)
    {
        string script = Path.Combine(RootPath, "install-portable.sh");
        if (!IsPortableInstall(Environment.ProcessPath) || !File.Exists(script) ||
            !File.Exists(archive) || !File.Exists(archive + ".sha256")) return false;
        try
        {
            var start = new ProcessStartInfo("bash") { UseShellExecute = false,
                CreateNoWindow = true };
            start.ArgumentList.Add(script);
            start.ArgumentList.Add(archive);
            return Process.Start(start) is not null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or
            InvalidOperationException or IOException) { return false; }
    }
}
