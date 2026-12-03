using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using LuaToolsGui.Models;
using LuaToolsGui.Services.Downloads;
using Microsoft.Extensions.Logging;

namespace LuaToolsGui.Services;

/// <summary>The outcome of making SteamAutoCrack runnable, so callers can say what actually happened.</summary>
public enum SacPrepareResult
{
    Ready,
    /// <summary>The user declined the .NET runtime installer's elevation prompt. Not an error.</summary>
    RuntimeDeclined,
    /// <summary>The runtime installed but Windows wants a reboot before it can be used.</summary>
    RuntimeNeedsRestart,
    RuntimeFailed,
}

/// <summary>
/// Downloads and launches SteamAutoCrack (SteamAutoCracks/Steam-auto-crack).
/// </summary>
/// <remarks>
/// <para>We can only <b>open</b> it. The published release contains a single GUI exe with no
/// SteamAutoCrack.CLI.exe, and that GUI parses no command-line arguments, so there is no way to hand it
/// an appid or a path. The user does everything inside their own window.</para>
///
/// <para>Their exe is a FRAMEWORK-DEPENDENT net10.0-windows single-file build: the bundle carries no
/// hostpolicy/coreclr/System.Private.CoreLib and declares Microsoft.WindowsDesktop.App, so it cannot
/// start without the .NET 10 <i>Desktop</i> runtime. <see cref="EnsureRuntimeAsync"/> installs that on
/// demand through Velopack's Runtimes API, which we already depend on for updates.</para>
///
/// <para>Update handling mirrors <see cref="DepotDownloaderService"/> and <see cref="SteamlessService"/>:
/// the installed release tag is recorded, re-checked at most every <see cref="ToolCheckInterval"/>, the
/// asset digest is verified before extracting, and <b>every failure path falls back to an existing exe
/// while still recording the attempt</b> so a failing check is not retried on the next click.</para>
/// </remarks>
public class SteamAutoCrackService(
    GithubProxy gh,
    CacheService cache,
    ILogger<SteamAutoCrackService> log)
{
    private static readonly string ToolDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LuaToolsGui", "steamautocrack");

    private static string ExePath => Path.Combine(ToolDir, "SteamAutoCrack.exe");

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    /// <summary>How long an up-to-date check is trusted before we ask GitHub again.</summary>
    private static readonly TimeSpan ToolCheckInterval = TimeSpan.FromHours(6);

    private readonly SemaphoreSlim _gate = new(1, 1);

    private static bool CheckedRecently(long lastMs) =>
        lastMs > 0 && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - lastMs < (long)ToolCheckInterval.TotalMilliseconds;

    // ── Runtime ──────────────────────────────────────────────────────

    /// <summary>
    /// SteamAutoCrack's release is a Windows GUI exe that needs the .NET 10 <i>Desktop</i> runtime. On
    /// Linux that runtime (and the tool itself) only runs under Wine/Proton, so the bootstrap below
    /// changes meaning: instead of installing the Windows runtime with an elevated installer (Velopack's
    /// Windows-only Runtimes API, removed in this port), we (a) refuse when there is no Wine to run the
    /// exe at all, and (b) otherwise treat the runtime bootstrap as out of scope — Wine surfaces its own
    /// "install .NET" dialog if the runtime is missing, which is a reasonable Linux-first fallback.
    /// </summary>
    private static bool WineAvailable() =>
        !string.IsNullOrEmpty(Which("wine")) || !string.IsNullOrEmpty(Which("wine64"));

    private static string? Which(string name)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            string candidate = Path.Combine(dir.Trim(), name);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>
    /// Is the exe runnable on THIS machine right now? On Windows this is "the .NET 10 Desktop runtime is
    /// installed"; on Linux it is "Wine/Proton is available to host it".
    /// </summary>
    public Task<bool> RuntimeInstalledAsync()
    {
        // Linux: no native runner, so Wine's presence is the practical gate. The in-Wine .NET runtime is
        // checked by Wine itself when the exe starts (native dialog), which is the honest Linux path.
        return Task.FromResult(WineAvailable());
    }

    /// <summary>
    /// Make sure the tool is actually runnable before handing the user a Windows-only exe. On Linux this
    /// requires Wine; there is no Windows runtime to install, so nothing else is fetched.
    /// </summary>
    public Task<SacPrepareResult> EnsureRuntimeAsync(
        IProgress<double?>? progress, CancellationToken ct = default)
    {
        progress?.Report(1);
        return Task.FromResult(WineAvailable() ? SacPrepareResult.Ready : SacPrepareResult.RuntimeFailed);
    }

    // ── Tool ─────────────────────────────────────────────────────────

    /// <summary>
    /// Ensure SteamAutoCrack is on disk and reasonably current. Null only if no usable copy exists.
    /// </summary>
    /// <param name="force">
    /// Skip the throttle. Load-bearing for the background-update path: <see cref="IsUpdateAvailableAsync"/>
    /// records the check timestamp, so without this the job it queues would see "checked recently" and
    /// skip the very download it was queued to perform.
    /// </param>
    public async Task<string?> EnsureToolAsync(
        IProgress<DownloadProgress>? progress, bool force = false, CancellationToken ct = default)
    {
        if (!force && File.Exists(ExePath) && CheckedRecently(cache.SteamAutoCrackCheckedAtMs)) return ExePath;

        await _gate.WaitAsync(ct);
        bool have = false;
        try
        {
            have = File.Exists(ExePath);
            if (!force && have && CheckedRecently(cache.SteamAutoCrackCheckedAtMs)) return ExePath; // won the race

            // A failed lookup still counts as "we looked", so an offline click backs off instead of
            // re-walking the whole GithubProxy mirror chain every time the button is pressed.
            void RecordAttempt() =>
                cache.SteamAutoCrackCheckedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            string url = $"https://api.github.com/repos/{AppConfig.SteamAutoCrackRepo}/releases/latest";
            using var res = await gh.SendAsync(url, ct);
            if (res is null || !res.IsSuccessStatusCode)
            {
                log.LogDebug("SteamAutoCrack release lookup failed: {Status}", res?.StatusCode);
                if (have) RecordAttempt();
                return have ? ExePath : null;
            }

            var release = JsonSerializer.Deserialize<GithubRelease>(await res.Content.ReadAsStringAsync(ct), JsonOpts);
            var asset = release?.Assets.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            if (asset is null)
            {
                log.LogDebug("SteamAutoCrack release has no .zip asset");
                if (have) RecordAttempt();
                return have ? ExePath : null;
            }

            if (!force && have && !string.IsNullOrEmpty(release!.TagName)
                             && string.Equals(release.TagName, cache.SteamAutoCrackVersion, StringComparison.Ordinal))
            {
                RecordAttempt();
                return ExePath;
            }

            Directory.CreateDirectory(ToolDir);
            string zipPath = Path.Combine(ToolDir, "steamautocrack.zip");
            var sink = progress is null ? null : new ProgressRelay<double?>(f =>
                progress.Report(new DownloadProgress(
                    (long)((f ?? 0) * asset.Size), asset.Size > 0 ? asset.Size : null)));
            await gh.DownloadAsync(asset.DownloadUrl, zipPath, sink, ct);

            // Verify before extracting over a working copy: we launch this binary afterwards.
            if (!AssetHash.Matches(zipPath, asset.Digest))
            {
                log.LogDebug("SteamAutoCrack asset digest mismatch; keeping the existing copy");
                try { File.Delete(zipPath); } catch { }
                if (have) RecordAttempt();
                return have ? ExePath : null;
            }

            // Extract preserving the TREE. Unlike DepotDownloader's flat zip, Goldberg/ and TEMP/ sit
            // beside the exe and their code resolves those from its own base directory, so flattening
            // would break the bundled emulator and the seeded app list.
            //
            // This throws if the user has SteamAutoCrack OPEN (the exe is locked) - which a background
            // update can easily hit. That is caught below, falls back to the existing copy and records
            // the attempt, so it simply retries after the next interval. Not a case worth blocking on.
            ZipFile.ExtractToDirectory(zipPath, ToolDir, overwriteFiles: true);
            try { File.Delete(zipPath); } catch { /* leftover zip is harmless */ }

            if (!File.Exists(ExePath))
            {
                if (have) RecordAttempt();
                return have ? ExePath : null;
            }

            cache.SteamAutoCrackVersion = release!.TagName;
            RecordAttempt();
            return ExePath;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            log.LogDebug(ex, "Obtaining SteamAutoCrack failed");
            if (have) cache.SteamAutoCrackCheckedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return have ? ExePath : null;
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Open it immediately when nothing needs downloading. False means the caller should run the full
    /// job (which installs the runtime and/or the tool).
    /// </summary>
    /// <remarks>
    /// This exists so a launch that transfers zero bytes never touches the queue: a queued job would
    /// flash a progress row and, worse, leave a permanent entry in the user's download history next to
    /// their real game downloads.
    ///
    /// The runtime check is not redundant with <c>File.Exists</c>. A framework-dependent exe with no
    /// runtime still STARTS, and then shows Windows' own "you must install .NET" dialog - so skipping it
    /// would hand the user that dialog instead of our install flow.
    /// </remarks>
    public async Task<bool> TryLaunchIfReadyAsync(CancellationToken ct = default)
    {
        if (!File.Exists(ExePath)) return false;
        if (!await RuntimeInstalledAsync()) return false;
        return Launch();
    }

    /// <summary>
    /// Throttled "is there a newer build?" probe. No download, and never blocks a launch.
    /// </summary>
    /// <remarks>
    /// Returns false when already current, when the 6h window has not elapsed, and on any failure -
    /// recording the attempt each time so an offline machine does not re-walk the mirror chain on every
    /// click. A true result is expected to be followed by <c>EnsureToolAsync(force: true)</c>.
    /// </remarks>
    public async Task<bool> IsUpdateAvailableAsync(CancellationToken ct = default)
    {
        if (!File.Exists(ExePath)) return false;
        if (CheckedRecently(cache.SteamAutoCrackCheckedAtMs)) return false;

        await _gate.WaitAsync(ct);
        try
        {
            if (CheckedRecently(cache.SteamAutoCrackCheckedAtMs)) return false; // won the race

            void RecordAttempt() =>
                cache.SteamAutoCrackCheckedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            string url = $"https://api.github.com/repos/{AppConfig.SteamAutoCrackRepo}/releases/latest";
            using var res = await gh.SendAsync(url, ct);
            if (res is null || !res.IsSuccessStatusCode) { RecordAttempt(); return false; }

            var release = JsonSerializer.Deserialize<GithubRelease>(await res.Content.ReadAsStringAsync(ct), JsonOpts);
            RecordAttempt();

            return !string.IsNullOrEmpty(release?.TagName)
                && !string.Equals(release!.TagName, cache.SteamAutoCrackVersion, StringComparison.Ordinal);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            log.LogDebug(ex, "Checking for a SteamAutoCrack update failed");
            cache.SteamAutoCrackCheckedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return false;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Open SteamAutoCrack's window. Fire-and-forget; we don't wait for it to exit.</summary>
    public bool Launch()
    {
        if (!File.Exists(ExePath)) return false;
        try
        {
            // On Linux the exe is hosted by Wine (the runtime gate in EnsureRuntimeAsync). WorkingDirectory
            // matters on both platforms: their exe looks for Goldberg/ and TEMP/ next to itself.
            var psi = new ProcessStartInfo(Which("wine") ?? Which("wine64") ?? ExePath)
            {
                WorkingDirectory = ToolDir,
                UseShellExecute = false,
            };
            if (WineAvailable()) psi.ArgumentList.Add(ExePath);
            Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            log.LogDebug(ex, "Launching SteamAutoCrack failed");
            return false;
        }
    }
}
