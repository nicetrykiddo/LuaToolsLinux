using System.IO;
using System.Reflection;
using System.Text.Json;

namespace LuaToolsGui.Services;

/// <summary>
/// Silent background auto-update via GitHub Releases (replaces Velopack, which is Windows-native).
/// Checks the latest release on launch, downloads the AppImage in the
/// background, and stages it to apply on next exit / manual "restart to update".
/// <para>
/// Resilience mirrors the old Velopack flow: (1) every GitHub request is routed through
/// <see cref="GithubProxy"/> so mirror fallback applies in blocked/throttled regions; (2) the repos in
/// <see cref="AppConfig.GithubReleasesRepos"/> are tried in order, so if the PRIMARY repo is gone entirely
/// (banned / DMCA'd / account removed — something the mirrors can't fix) the check falls through to a
/// backup repo. The first repo that yields a usable NEWER release wins.
/// </para>
/// </summary>
public class UpdateService
{
    private readonly GithubProxy _github = new();

    // ── Packaging ────────────────────────────────────────────────
    // AppImage mounts its contents in a temporary directory. APPIMAGE points to the actual file
    // launched by the user, while AppContext.BaseDirectory points inside that temporary mount.
    private static string? InstalledAppImage => OperatingSystem.IsLinux() &&
        Environment.GetEnvironmentVariable("APPIMAGE") is { } path &&
        Path.IsPathFullyQualified(path) && File.Exists(path) ? path : null;

    /// <summary>Raised on the thread pool when an update has finished downloading and is ready.</summary>
    public event Action? UpdateReady;
    /// <summary>Notifies package-managed users about newer source revisions without touching pacman.</summary>
    public event Action<string>? PackageUpdateAvailable;

    public string? PackageRevisionStatus { get; private set; }

    private string? _stagedAsset;
    private string? _stagedPortableArchive;
    private bool _willApplyOnExit;
    private bool _manuallyRequestedUpdate;
    private readonly SemaphoreSlim _checkGate = new(1, 1);

    /// <summary>True once an update is downloaded and waiting to be applied.</summary>
    public bool HasStagedUpdate => _stagedAsset is not null || _stagedPortableArchive is not null;

    /// <summary>
    /// Check for, download, and stage an update. Tries each repo in <see cref="AppConfig.GithubReleasesRepos"/>
    /// in order until one yields a usable update; the first success wins. No-op unless running an installed
    /// AppImage build (so `dotnet run` / dev builds never self-update).
    /// </summary>
    public async Task CheckAndStageAsync(bool manual = false)
    {
        if (!manual && !new SettingsService().AutomaticApplicationUpdates) return;
        await _checkGate.WaitAsync();
        try
        {
            if (HasStagedUpdate)
            {
                if (manual) _manuallyRequestedUpdate = true;
                return;
            }
            await CheckAndStageCoreAsync();
            if (manual && HasStagedUpdate) _manuallyRequestedUpdate = true;
        }
        finally { _checkGate.Release(); }
    }

    private async Task CheckAndStageCoreAsync()
    {
        string channel = new SettingsService().UpdateChannel;
        if (PortableReleaseUpdate.IsPortableInstall(Environment.ProcessPath))
        {
            _stagedPortableArchive = await PortableReleaseUpdate.StageIfNewerAsync(
                _github, Assembly.GetEntryAssembly()?.GetName().Version, channel: channel);
            if (_stagedPortableArchive is not null)
            {
                _willApplyOnExit = true;
                UpdateReady?.Invoke();
            }
            return;
        }
        string? installed = InstalledAppImage;
        if (installed is null)
        {
            // Arch packages belong to pacman; report a newer main revision but never mutate /usr/lib.
            PackageRevisionStatus = await CheckPackageMainRevisionAsync();
            if (PackageRevisionStatus?.StartsWith("Update available:", StringComparison.Ordinal) == true)
                PackageUpdateAvailable?.Invoke(PackageRevisionStatus);
            return;
        }

        var current = Assembly.GetEntryAssembly()?.GetName().Version;
        if (current is null) return;

        foreach (var repo in AppConfig.GithubReleasesRepos)
        {
            try
            {
                var tag = await FetchLatestTagAsync(repo, channel);
                Version? latest = TagToVersion(tag);
                if (latest is null) continue;
                if (latest <= current) return; // up to date, and the cascade stops here

                var asset = await FindVerifiedAssetAsync(repo, tag!);
                if (asset is null) continue; // Never install an unsigned/unhashed asset.

                // Staging beside the target makes replacement atomic on the same filesystem.
                string stagePath = Path.Combine(Path.GetDirectoryName(installed)!,
                    "." + Path.GetFileName(installed) + ".update-" + Guid.NewGuid().ToString("N"));
                string digestPath = stagePath + ".sha256";
                try
                {
                    await _github.DownloadAsync(asset.Url, stagePath, progress: null);
                    await _github.DownloadAsync(asset.ChecksumUrl, digestPath, progress: null);
                    string digest = await File.ReadAllTextAsync(digestPath);
                    if (!PortableReleaseUpdate.ChecksumMatches(digest, asset.Name, stagePath))
                        continue; // Never replace a working AppImage with unverified data.
                    _stagedAsset = stagePath;
                    _willApplyOnExit = true;
                    UpdateReady?.Invoke();
                    return; // verified and staged
                }
                finally
                {
                    try { File.Delete(digestPath); } catch (IOException) { }
                    if (_stagedAsset != stagePath)
                        try { File.Delete(stagePath); } catch (IOException) { }
                }
            }
            catch
            {
                // This repo is unreachable/gone (or a download failed). Fall through to the next backup.
            }
        }
        // Every repo failed (offline, or all repos down). Fail silently, retry next launch.
    }

    /// <summary>Apply the staged update now and relaunch into the new version.</summary>
    public void ApplyAndRestart(string[]? restartArgs = null)
    {
        if (!ApplyStaged()) return;

        string? installed = InstalledAppImage;
        if (installed is null) return;
        var psi = new System.Diagnostics.ProcessStartInfo(installed);
        psi.UseShellExecute = false;
        foreach (var arg in restartArgs ?? []) psi.ArgumentList.Add(arg);
        try { System.Diagnostics.Process.Start(psi); } catch { /* relaunch best-effort */ }
        Environment.Exit(0);
    }

    /// <summary>Apply the staged update after the app exits (no forced restart).</summary>
    public void ApplyOnExit() => _willApplyOnExit = true;

    /// <summary>True if a previously-requested exit-time apply is now pending.</summary>
    public bool ShouldApplyOnExit() => _willApplyOnExit;

    /// <summary>Called when the desktop session exits after its services have stopped.</summary>
    public bool TryApplyOnExit() => _willApplyOnExit &&
        (_manuallyRequestedUpdate || new SettingsService().AutomaticApplicationUpdates) &&
        (_stagedPortableArchive is { } archive
            ? PortableReleaseUpdate.LaunchInstaller(archive)
            : ApplyStaged());

    private bool ApplyStaged()
    {
        string? installed = InstalledAppImage;
        if (installed is null || _stagedAsset is null || !File.Exists(_stagedAsset)) return false;
        try
        {
            // Replace the running AppImage in place. On Unix replacing an executing file is fine —
            // the running instance keeps its open inode and the new one takes effect on relaunch.
            File.Move(_stagedAsset, installed, overwrite: true);
            if (OperatingSystem.IsLinux()) File.SetUnixFileMode(installed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                                                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            _stagedAsset = null;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task<string?> FetchLatestTagAsync(string repo, string channel)
    {
        string endpoint = channel == "Beta" ? "/releases?per_page=20" : "/releases/latest";
        using var res = await _github.SendAsync(
            $"https://api.github.com/repos/{repo}{endpoint}");
        if (res is null || !res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStreamAsync());
        if (channel != "Beta")
            return doc.RootElement.TryGetProperty("tag_name", out var tag) ? tag.GetString() : null;
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        return doc.RootElement.EnumerateArray()
            .Where(x => x.GetProperty("draft").ValueKind == JsonValueKind.False)
            .Select(x => x.GetProperty("tag_name").GetString())
            .Where(x => TagToVersion(x) is not null)
            .OrderByDescending(TagToVersion)
            .FirstOrDefault();
    }

    private sealed record VerifiedAsset(string Url, string ChecksumUrl, string Name);

    private async Task<VerifiedAsset?> FindVerifiedAssetAsync(string repo, string tag)
    {
        // Only AppImage + its matching SHA-256 sidecar may replace the current AppImage.
        string api = $"https://api.github.com/repos/{repo}/releases/tags/{Uri.EscapeDataString(tag)}";
        using var res = await _github.SendAsync(api);
        if (res is null || !res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStreamAsync());
        if (!doc.RootElement.TryGetProperty("assets", out var assets) ||
            assets.ValueKind != JsonValueKind.Array) return null;
        var candidates = assets.EnumerateArray()
            .Where(a => a.TryGetProperty("browser_download_url", out var url) &&
                        url.ValueKind == JsonValueKind.String &&
                        a.TryGetProperty("name", out var name) &&
                        name.ValueKind == JsonValueKind.String)
            .Select(a => (Url: a.GetProperty("browser_download_url").GetString()!,
                          Name: a.GetProperty("name").GetString()!))
            .Where(a => a.Url.StartsWith($"https://github.com/{repo}/releases/download/",
                StringComparison.Ordinal))
            .ToList();
        var image = candidates.FirstOrDefault(asset => asset.Name.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase));
        if (image.Url is null) return null;
        var hash = candidates.FirstOrDefault(asset => asset.Name == image.Name + ".sha256");
        return hash.Url is null ? null : new VerifiedAsset(image.Url, hash.Url, image.Name);
    }

    /// <summary>For -git builds, determine whether current main contains newer commits.</summary>
    private async Task<string?> CheckPackageMainRevisionAsync()
    {
        string? info = Assembly.GetEntryAssembly()?
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        int plus = info?.IndexOf('+') ?? -1;
        if (plus < 0) return null;
        string revision = info![(plus + 1)..];
        if (revision.Length is < 7 or > 40 || !revision.All(Uri.IsHexDigit))
            return null;

        const string repo = "nicetrykiddo/LuaToolsLinux";
        using var res = await _github.SendAsync(
            $"https://api.github.com/repos/{repo}/compare/{revision}...main");
        if (res is null || !res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStreamAsync());
        if (!doc.RootElement.TryGetProperty("status", out var status)) return null;
        int commits = doc.RootElement.TryGetProperty("ahead_by", out var ahead) &&
                      ahead.TryGetInt32(out int value) ? value : 0;
        return status.GetString() switch
        {
            "ahead" when commits > 0 =>
                $"Update available: main has {commits} newer commits. Install through your package manager or rebuild the source package.",
            "identical" => "Your installed source matches main.",
            "diverged" => "Your build has diverged from main. Review changes before updating.",
            "behind" => "Your installed source is ahead of main.",
            _ => null,
        };
    }

    /// <summary>Parse "v1.2.3" / "1.2.3.4" tags into a comparable version.</summary>
    private static Version? TagToVersion(string? tag)
    {
        if (string.IsNullOrEmpty(tag)) return null;
        var v = tag.TrimStart('v', 'V');
        var dash = v.IndexOf('-');
        if (dash >= 0) v = v[..dash];                   // prerelease suffix, ignored
        return Version.TryParse(v, out var version) ? version : null;
    }
}
