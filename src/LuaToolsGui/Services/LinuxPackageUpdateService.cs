using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace LuaToolsGui.Services;

/// <summary>
/// Arch updates without a shell or in-app password prompt. AUR builds run as the
/// normal user; only the final pacman transaction uses the desktop's Polkit agent.
/// SLSsteam updates use AceSLS's official, SHA-256-verified Arch release.
/// </summary>
public sealed class LinuxPackageUpdateService(GithubProxy github)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private const string Pacman = "/usr/bin/pacman";
    private const string Pkexec = "/usr/bin/pkexec";
    private const string Repo = "nicetrykiddo/LuaToolsLinux";
    private const string UpstreamSls = "AceSLS/SLSsteam";
    internal sealed record SlsRelease(string Tag, string AssetUrl, string Digest, string AssetName);

    public static bool CanManageArchPackages =>
        OperatingSystem.IsLinux() && File.Exists(Pacman) && File.Exists(Pkexec);

    internal static bool IsValidSha256Digest(string? digest) =>
        digest is { Length: 71 } &&
        digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) &&
        digest.AsSpan(7).ToString().All(Uri.IsHexDigit);

    internal static bool IsSlsNewer(string installed, string published)
    {
        // Upstream publishes date-based release versions (e.g. 20261202213223).
        // -git packages include a revision suffix, for example
        // 20261112130346.r25.gab6ea9d-1. Compare the timestamp prefix only.
        string local = installed.Split('-', 2)[0].Split('.', 2)[0];
        return long.TryParse(local, out long current) &&
               long.TryParse(published, out long latest) && latest > current;
    }

    internal static bool MatchesSlsGitCommit(string installed, string releaseSha)
    {
        string version = installed.Split('-', 2)[0];
        int marker = version.LastIndexOf(".g", StringComparison.Ordinal);
        if (marker < 0) return false;
        string shortSha = version[(marker + 2)..];
        return shortSha.Length is >= 7 and <= 40 && shortSha.All(Uri.IsHexDigit) &&
               releaseSha.StartsWith(shortSha, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Null means no newer package, or this is not an Arch package-managed install.</summary>
    internal async Task<SlsRelease?> CheckSlsAsync(CancellationToken ct = default)
    {
        if (!CanManageArchPackages || NativeSlsInstallation.Find() is not { IsPackaged: true })
            return null;
        // The official GitHub Arch release is named slssteam-git even though
        // there is no slssteam-git AUR package. Older installs may use slssteam.
        var installed = await RunAsync(Pacman, ["-Q", "slssteam-git"], ct: ct);
        if (installed.Code != 0)
            installed = await RunAsync(Pacman, ["-Q", "slssteam"], ct: ct);
        if (installed.Code != 0) return null;
        string[] parts = installed.Output.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || parts[0] is not ("slssteam" or "slssteam-git")) return null;

        using var response = await github.SendAsync(
            "https://api.github.com/repos/" + UpstreamSls + "/releases/latest", ct);
        if (response is null || !response.IsSuccessStatusCode) return null;
        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
        var root = json.RootElement;
        string? tag = root.GetProperty("tag_name").GetString();
        if (tag is null || !IsSlsNewer(parts[1], tag)) return null;
        // The -git package keeps its original timestamp even after a newer
        // release is installed (r25.gab6ea9d). Avoid an endless reinstall
        // prompt when its commit already equals the latest release tag.
        if (parts[1].Contains(".g", StringComparison.Ordinal))
        {
            using var commitResponse = await github.SendAsync(
                "https://api.github.com/repos/" + UpstreamSls + "/commits/" + tag, ct);
            if (commitResponse is { IsSuccessStatusCode: true })
            {
                using var commitJson = JsonDocument.Parse(
                    await commitResponse.Content.ReadAsStreamAsync(ct));
                if (commitJson.RootElement.TryGetProperty("sha", out var sha) &&
                    sha.GetString() is { } commitSha &&
                    MatchesSlsGitCommit(parts[1], commitSha))
                    return null;
            }
        }
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return null;

        // Only the official upstream Arch package, never an arbitrary .so, script, or Moon fork.
        foreach (var item in assets.EnumerateArray())
        {
            string? name = item.TryGetProperty("name", out var n) ? n.GetString() : null;
            string? url = item.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
            string? digest = item.TryGetProperty("digest", out var d) ? d.GetString() : null;
            if (name != "SLSsteam-x86_64-Archlinux-release.pkg.tar.zst" ||
                url is null ||
                !url.StartsWith("https://github.com/" + UpstreamSls + "/releases/download/",
                    StringComparison.Ordinal) ||
                !IsValidSha256Digest(digest)) continue;
            return new SlsRelease(tag, url, digest!, name);
        }
        return null;
    }

    public async Task<string> UpdateSlsAsync(IProgress<string>? status = null,
        CancellationToken ct = default)
    {
        if (!CanManageArchPackages)
            return "Automatic SLSsteam package upgrades need Arch pacman and pkexec with a Polkit agent.";
        await _gate.WaitAsync(ct);
        string? file = null;
        try
        {
            status?.Report("Checking official upstream SLSsteam releases…");
            var release = await CheckSlsAsync(ct);
            if (release is null)
                return "No newer verified SLSsteam Arch package found, or SLSsteam is not pacman-managed.";
            string stage = Path.Combine(AppPaths.DataDir, "updates");
            Directory.CreateDirectory(stage);
            file = Path.Combine(stage, "slssteam-" + release.Tag + "-" + Guid.NewGuid().ToString("N") + ".pkg.tar.zst");
            status?.Report("Downloading official SLSsteam " + release.Tag + "…");
            await github.DownloadAsync(release.AssetUrl, file, null, ct);
            string? want = AssetHash.ParseDigest(release.Digest);
            if (want is null || !AssetHash.OfFile(file).Equals(want, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SLSsteam SHA-256 verification failed. Nothing was installed.");

            status?.Report("Package verified. Requesting system authentication…");
            var installed = await InstallPackageAsync(file);
            if (installed.Code != 0) return PackageError(installed);
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(home))
            {
                string legacy = Path.Combine(home, ".local", "share", "SLSsteam", "SLSsteam.so");
                try
                {
                    string? backup = SlsUserModuleSync.SyncExisting(
                        "/usr/lib/libSLSsteam.so", legacy);
                    return "Upstream SLSsteam " + release.Tag + " installed by pacman." +
                        (backup is { Length: > 0 }
                            ? " Legacy Steam module synchronized. Original backed up to " + backup + "."
                            : backup == "" ? " Legacy Steam module already matches the package." : "") +
                        " Fully exit and restart Steam to load it.";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                    InvalidDataException or System.ComponentModel.Win32Exception)
                {
                    return "Upstream SLSsteam " + release.Tag + " installed by pacman, but the " +
                        "legacy Steam module could not be synchronized: " + ex.Message +
                        ". Run scripts/install-arch.sh to repair it, then fully restart Steam.";
                }
            }
            return "Upstream SLSsteam " + release.Tag +
                " installed by pacman. Fully exit and restart Steam to load it.";
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or JsonException or
            System.ComponentModel.Win32Exception or UnauthorizedAccessException or InvalidDataException)
        { return "SLSsteam update failed: " + ex.Message; }
        finally
        {
            if (file is not null) try { File.Delete(file); } catch (IOException) { }
            _gate.Release();
        }
    }

    public async Task<string> RebuildLuaToolsAsync(IProgress<string>? status = null,
        CancellationToken ct = default)
    {
        if (!CanManageArchPackages) return "LuaTools package rebuilds require Arch pacman and pkexec.";
        await _gate.WaitAsync(ct);
        string? work = null;
        try
        {
            var owned = await RunAsync(Pacman, ["-Q", "luatools-linux-git"], ct: ct);
            if (owned.Code != 0)
                return "This LuaTools installation is not the luatools-linux-git Arch package. Use its original installer.";
            foreach (string tool in new[] { "/usr/bin/git", "/usr/bin/makepkg", "/usr/bin/dotnet" })
                if (!File.Exists(tool)) return "Missing build tool " + tool +
                    ". Install the AUR build dependencies with pacman first.";

            work = Path.Combine(AppPaths.DataDir, "updates", "luatools-build-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            string checkout = Path.Combine(work, "LuaToolsLinux");
            status?.Report("Downloading the latest LuaToolsLinux main source…");
            var cloned = await RunAsync("/usr/bin/git",
                ["clone", "--depth", "1", "--branch", "main", "https://github.com/" + Repo + ".git", checkout],
                work, ct);
            if (cloned.Code != 0) return "Could not fetch LuaTools source: " + cloned.Tail;

            // No recompilation or privileged pacman transaction if this exact revision
            // is already running. Source-built packages retain the Git SHA in version info.
            var latest = await RunAsync("/usr/bin/git", ["rev-parse", "HEAD"], checkout, ct);
            string? info = System.Reflection.Assembly.GetEntryAssembly()?
                .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
                .FirstOrDefault()?.InformationalVersion;
            string? current = info?.Split('+').LastOrDefault();
            if (latest.Code == 0 && current is { Length: 40 } &&
                latest.Output.Trim().Equals(current, StringComparison.OrdinalIgnoreCase))
                return "LuaTools already matches the latest main commit. No rebuild necessary.";

            string recipe = Path.Combine(checkout, "packaging", "aur");
            if (!File.Exists(Path.Combine(recipe, "PKGBUILD")))
                return "Official LuaTools Arch packaging recipe was not found. No changes made.";

            status?.Report("Building LuaTools as your normal user (not root)…");
            var built = await RunAsync("/usr/bin/makepkg", ["--cleanbuild", "--noconfirm"], recipe, ct);
            if (built.Code != 0)
                return "LuaTools package build failed. " + built.Tail +
                    " Check that the AUR dependencies (including dotnet-sdk-10.0) are installed.";

            var available = await RunAsync("/usr/bin/makepkg", ["--packagelist"], recipe, ct);
            string[] candidatePaths = available.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim()).Where(x => Path.GetFileName(x).StartsWith("luatools-linux-git-",
                    StringComparison.Ordinal) && x.EndsWith(".pkg.tar.zst", StringComparison.Ordinal) &&
                    File.Exists(x)).ToArray();
            // makepkg --packagelist can use the static PKGBUILD version instead of the
            // dynamically generated -git revision. This workspace is fresh, so any
            // built matching package here necessarily belongs to this build.
            if (candidatePaths.Length == 0)
                candidatePaths = Directory.GetFiles(recipe, "luatools-linux-git-*.pkg.tar.zst");
            if (candidatePaths.Length != 1)
                return "Build finished, but its package could not be identified safely. No installation attempted.";

            status?.Report("Package built. Requesting system authentication to install with pacman…");
            var installed = await InstallPackageAsync(candidatePaths[0]);
            if (installed.Code != 0) return PackageError(installed);
            return "LuaTools updated through pacman. Restart LuaTools to use the new version.";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return "LuaTools build cancelled."; }
        catch (Exception ex) when (ex is IOException or
            System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        { return "LuaTools update failed: " + ex.Message; }
        finally
        {
            // This is our own uniquely named build workspace, never the user's Git checkout.
            if (work is not null) try { Directory.Delete(work, recursive: true); } catch { }
            _gate.Release();
        }
    }

    private static Task<CommandResult> InstallPackageAsync(string path)
    {
        // The desktop's registered Polkit agent provides the native authentication dialog.
        // Do not run a shell, collect passwords, or ask makepkg to build as root.
        // GUI processes have no controlling terminal: require the desktop's
        // registered Polkit agent instead of hanging on pkexec's text fallback.
        return RunAsync(Pkexec,
            ["--disable-internal-agent", Pacman, "-U", "--noconfirm", "--", Path.GetFullPath(path)]);
    }

    private static string PackageError(CommandResult result) =>
        result.Code == 126 ? "Authentication cancelled. No package was installed." :
        result.Code == 127 ? "Polkit authentication unavailable. Start a graphical Polkit agent for your desktop/window manager." :
        "pacman returned " + result.Code + ": " + result.Tail;

    private sealed record CommandResult(int Code, string Output)
    {
        internal string Tail => Output.Length > 700 ? Output[^700..].Trim() : Output.Trim();
    }

    private static async Task<CommandResult> RunAsync(string binary, string[] args,
        string? workingDirectory = null, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(binary)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        if (workingDirectory is not null) psi.WorkingDirectory = workingDirectory;
        foreach (string arg in args) psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi) ?? throw new IOException("Could not start " + binary);
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(ct);
        Task<string> stderr = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        return new CommandResult(process.ExitCode, (await stdout) + "\n" + (await stderr));
    }
}
