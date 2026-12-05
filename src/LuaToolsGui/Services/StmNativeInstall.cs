using System.ComponentModel;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace LuaToolsGui.Services;

/// <summary>
/// Optional interoperability with an already installed STM executable. STM is AGPL-3.0;
/// LuaTools invokes it as a separate process and never bundles its source/plugins.
/// Both LuaTools frontends read the same small per-app status files, so no window owns
/// the native install job. Steam remains responsible for downloading the game.
/// </summary>
internal static class StmNativeInstall
{
    internal sealed record Status(long AppId, string Phase, string Message, DateTimeOffset UpdatedUtc)
    {
        public bool Busy => Phase is "preparing" or "running";
    }

    private static readonly ConcurrentDictionary<long, byte> InFlight = [];
    private static string StatusRoot => Path.Combine(AppPaths.DataDir, "native-installs");

    internal static string? FindExecutable()
    {
        if (!OperatingSystem.IsLinux()) return null;
        var candidates = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(Path.IsPathFullyQualified)
            .Select(dir => Path.Combine(dir, "stm"))
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local", "bin", "stm"));
        return candidates.FirstOrDefault(File.Exists);
    }

    internal static bool IsAvailable => FindExecutable() is not null;

    internal static string? ImportedLuaPath(SteamService steam, long appId)
    {
        if (appId <= 0 || appId > uint.MaxValue || steam.StPlugInDir is not { } dir) return null;
        string file = Path.Combine(dir, $"{appId}.lua");
        return File.Exists(file) ? file : null;
    }

    internal static Status? Read(long appId)
    {
        if (appId <= 0 || appId > uint.MaxValue) return null;
        try
        {
            string path = Path.Combine(StatusRoot, $"{appId}.json");
            if (!File.Exists(path)) return null;
            var result = JsonSerializer.Deserialize<Status>(File.ReadAllText(path));
            if (result?.AppId != appId || DateTimeOffset.UtcNow - result.UpdatedUtc > TimeSpan.FromDays(7))
                return null;
            return result.Busy && DateTimeOffset.UtcNow - result.UpdatedUtc > TimeSpan.FromMinutes(6)
                ? result with { Phase = "failed", Message = "Previous native installer stopped unexpectedly." }
                : result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    internal static Status[] Snapshot() 
    {
        if (!Directory.Exists(StatusRoot)) return [];
        try
        {
            return Directory.EnumerateFiles(StatusRoot, "*.json")
                .Select(path => long.TryParse(Path.GetFileNameWithoutExtension(path), out long id)
                    ? Read(id) : null)
                .OfType<Status>()
                .OrderByDescending(status => status.UpdatedUtc)
                .Take(80).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    internal static Status BuildStatus(long appId, string phase, string message) =>
        new(appId, phase, message, DateTimeOffset.UtcNow);

    private static void Save(Status state)
    {
        Directory.CreateDirectory(StatusRoot);
        string path = Path.Combine(StatusRoot, $"{state.AppId}.json");
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(state));
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temp, path, overwrite: true);
        }
        finally { try { File.Delete(temp); } catch { } }
    }

    internal static bool Start(long appId, SteamService steam, CancellationToken stopping)
    {
        if (!IsAvailable || ImportedLuaPath(steam, appId) is null || stopping.IsCancellationRequested)
            return false;
        if (Read(appId)?.Busy == true || !InFlight.TryAdd(appId, 0)) return false;
        try { Save(BuildStatus(appId, "preparing", "Starting STM native install…")); }
        catch
        {
            InFlight.TryRemove(appId, out _);
            return false;
        }
        _ = Task.Run(async () =>
        {
            try { await RunAsync(appId, steam, stopping); }
            finally { InFlight.TryRemove(appId, out _); }
        }, CancellationToken.None);
        return true;
    }

    internal static async Task<Status> RunAsync(
        long appId, SteamService steam, CancellationToken ct,
        string? executableOverride = null,
        Func<CancellationToken, Task<string?>>? readinessCheck = null)
    {
        string? lua = ImportedLuaPath(steam, appId);
        string? executable = executableOverride ?? FindExecutable();
        if (lua is null || executable is null)
            return BuildStatus(appId, "failed", "STM is not installed or this game has no imported Lua.");

        try
        {
            // A FileStream lock survives async thread switches; Mutex ownership does not.
            // Keep the lock for the entire native install so both frontends cannot race STM.
            Directory.CreateDirectory(StatusRoot);
            using var exclusive = new FileStream(Path.Combine(StatusRoot, ".install.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

            // An imported Lua cannot start a Steam download while Steam is closed.
            // Never restart a running session automatically; preserve other downloads.
            Save(BuildStatus(appId, "running", "Checking the Steam session…"));
            string? notReady = await (readinessCheck ??
                (token => SteamSessionPreflight.EnsureAsync(steam, token)))(ct);
            if (notReady is not null)
            {
                var blocked = BuildStatus(appId, "failed", notReady);
                Save(blocked);
                return blocked;
            }

            Save(BuildStatus(appId, "running", "Preparing this game's depots with STM…"));
            var psi = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("add");
            psi.ArgumentList.Add(lua);
            psi.ArgumentList.Add("--lock");
            psi.ArgumentList.Add("--install");
            using var process = Process.Start(psi) ??
                throw new IOException("STM could not be started.");
            using var bounded = CancellationTokenSource.CreateLinkedTokenSource(ct);
            bounded.CancelAfter(TimeSpan.FromMinutes(4));
            var output = ReadBoundedAsync(process.StandardOutput, bounded.Token);
            var errors = ReadBoundedAsync(process.StandardError, bounded.Token);
            try { await process.WaitForExitAsync(bounded.Token); }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                throw;
            }
            string stdout = await output;
            string stderr = await errors;
            Status result = Interpret(appId, process.ExitCode, stdout, stderr);
            Save(result);
            return result;
        }
        catch (OperationCanceledException)
        {
            var cancelled = BuildStatus(appId, "failed",
                ct.IsCancellationRequested ? "Native installation cancelled." :
                    "STM timed out while preparing the install. Check Steam Downloads.");
            Save(cancelled);
            return cancelled;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   Win32Exception or InvalidOperationException)
        {
            var failed = BuildStatus(appId, "failed", "Native installer could not start: " + ex.Message);
            Save(failed);
            return failed;
        }

    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader, CancellationToken ct)
    {
        var result = new StringBuilder();
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            // Continue draining the stream, but cap all retained output.
            if (result.Length < 65_536)
                result.AppendLine(line.Length > 2048 ? line[..2048] : line);
        }
        return result.ToString();
    }

    internal static Status Interpret(long appId, int exitCode, string stdout, string stderr)
    {
        // STM explicitly distinguishes a successful native download from staging metadata.
        if (exitCode == 0 && stdout.Contains("fully installed in Steam", StringComparison.OrdinalIgnoreCase))
            return BuildStatus(appId, "installed", "STM confirms the game is installed in Steam.");
        if (exitCode == 0 && stdout.Contains("native download started in Steam", StringComparison.OrdinalIgnoreCase))
            return BuildStatus(appId, "started", "STM started the Steam download. See Steam Downloads.");
        if (stdout.Contains("Game added, but Steam has not started", StringComparison.OrdinalIgnoreCase))
            return BuildStatus(appId, "staged",
                "Steam has not started this download. Check Steam Downloads and the native integration; importing metadata alone is not installation.");
        if (exitCode == 0)
            return BuildStatus(appId, "staged",
                "STM returned successfully, but no native download was confirmed.");
        return BuildStatus(appId, "failed",
            stdout.Contains("native install command could not be sent", StringComparison.OrdinalIgnoreCase) ||
            stderr.Contains("SLSsteam API", StringComparison.OrdinalIgnoreCase)
                ? "STM could not reach SLSsteam's native install API. Check STM setup and Steam."
                : $"STM returned an error (exit {exitCode}). Check the STM diagnostics.");
    }
}
