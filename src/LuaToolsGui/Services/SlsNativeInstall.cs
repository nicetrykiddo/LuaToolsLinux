using System.Collections.Concurrent;
using System.Text.Json;

namespace LuaToolsGui.Services;

internal static class SlsNativeInstall
{
    internal sealed record Status(long AppId, string Phase, string Message, DateTimeOffset UpdatedUtc)
    {
        public bool Busy => Phase is "preparing" or "running";
        public string? Diagnostics { get; init; }
    }

    private static readonly ConcurrentDictionary<long, byte> InFlight = [];
    private static string StatusRoot => Path.Combine(AppPaths.DataDir, "native-installs");

    internal static bool IsAvailable => OperatingSystem.IsLinux() &&
        File.Exists(SlsManifestPinSync.ConfigPath);

    internal static string? ImportedLuaPath(SteamService steam, long appId)
    {
        if (appId is <= 0 or > uint.MaxValue || steam.StPlugInDir is not { } dir) return null;
        string path = Path.Combine(dir, $"{appId}.lua");
        return File.Exists(path) ? path : null;
    }

    internal static Status? Read(long appId)
    {
        if (appId is <= 0 or > uint.MaxValue) return null;
        try
        {
            string path = Path.Combine(StatusRoot, $"{appId}.json");
            if (!File.Exists(path)) return null;
            Status? status = JsonSerializer.Deserialize<Status>(File.ReadAllText(path));
            if (status?.AppId != appId ||
                DateTimeOffset.UtcNow - status.UpdatedUtc > TimeSpan.FromDays(7))
                return null;
            if (status.Phase == "staged")
                status = status with { Phase = "unconfirmed", Message = "No Steam download detected." };
            return status.Busy && DateTimeOffset.UtcNow - status.UpdatedUtc > TimeSpan.FromMinutes(6)
                ? status with { Phase = "failed", Message = "The previous Steam installation request stopped unexpectedly." }
                : status;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    internal static Status[] Snapshot()
    {
        try
        {
            return Directory.Exists(StatusRoot)
                ? Directory.EnumerateFiles(StatusRoot, "*.json")
                    .Select(path => long.TryParse(Path.GetFileNameWithoutExtension(path), out long id)
                        ? Read(id) : null)
                    .OfType<Status>()
                    .OrderByDescending(state => state.UpdatedUtc)
                    .Take(80).ToArray()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    internal static bool ClearStatus(long appId)
    {
        if (appId is <= 0 or > uint.MaxValue || InFlight.ContainsKey(appId)) return false;
        try
        {
            Directory.CreateDirectory(StatusRoot);
            using var gate = new FileStream(Path.Combine(StatusRoot, ".install.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            if (Read(appId)?.Busy == true) return false;
            File.Delete(Path.Combine(StatusRoot, $"{appId}.json"));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static Status BuildStatus(long appId, string phase, string message) =>
        new(appId, phase, message, DateTimeOffset.UtcNow);

    private static void Save(Status status)
    {
        Directory.CreateDirectory(StatusRoot);
        string path = Path.Combine(StatusRoot, $"{status.AppId}.json");
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(status));
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temp, path, overwrite: true);
        }
        finally { try { File.Delete(temp); } catch (IOException) { } }
    }

    internal static bool Start(long appId, SteamService steam, CancellationToken stop)
    {
        if (!OperatingSystem.IsLinux() || ImportedLuaPath(steam, appId) is null ||
            stop.IsCancellationRequested || Read(appId)?.Busy == true ||
            !InFlight.TryAdd(appId, 0)) return false;
        try { Save(BuildStatus(appId, "preparing", "Preparing Steam installation with SLSsteam…")); }
        catch
        {
            InFlight.TryRemove(appId, out _);
            return false;
        }
        _ = Task.Run(async () =>
        {
            try { await RunAsync(appId, steam, stop); }
            catch (Exception ex)
            {
                // A background failure must settle the UI rather than leaving
                // a permanent loading state. Never let the cleanup throw.
                try { Save(BuildStatus(appId, "failed",
                    "Install failed: " + Redact(ex.Message))); }
                catch (Exception saveError) when (saveError is IOException or
                    UnauthorizedAccessException) { }
            }
            finally { InFlight.TryRemove(appId, out _); }
        }, CancellationToken.None);
        return true;
    }

    internal static async Task<Status> RunAsync(long appId, SteamService steam, CancellationToken ct,
        string? configOverride = null, string? pipeOverride = null,
        Func<CancellationToken, Task<string?>>? readinessCheck = null,
        Action<string>? commandSender = null,
        Func<long, SteamLibraryService.InstallState?>? stateReader = null,
        TimeSpan? verificationWindow = null)
    {
        string? luaPath = ImportedLuaPath(steam, appId);
        if (luaPath is null)
            return BuildStatus(appId, "failed", "Import the game Lua before starting installation.");

        try
        {
            Directory.CreateDirectory(StatusRoot);
            using var gate = new FileStream(Path.Combine(StatusRoot, ".install.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            ct.ThrowIfCancellationRequested();

            Save(BuildStatus(appId, "running", "Checking the Steam session and imported depots…"));
            string? notReady = await (readinessCheck ??
                (token => SteamSessionPreflight.EnsureSlsAsync(steam, token)))(ct);
            if (notReady is not null)
                return Finish(BuildStatus(appId, "failed", notReady));

            LuaContents? lua = LuaFileParser.Parse(luaPath, appId);
            if (lua is null)
                return Finish(BuildStatus(appId, "failed", "The imported Lua could not be parsed."));

            string configPath = configOverride ?? SlsManifestPinSync.ConfigPath;
            long? slsLogPosition = configOverride is null ? SlsConfigReloadProbe.Snapshot() : null;
            var prepared = SlsGameRegistration.RegisterFile(configPath, appId, lua);
            Save(BuildStatus(appId, "running",
                $"Registered {prepared.DepotCount} depots and {prepared.DlcCount} DLC entries with SLSsteam…"));

            // Plugins are read when SLSsteam initializes its Lua environment.
            // If previously disabled, allow one full Steam restart before
            // attempting native installation with an incompletely initialized hook.
            if (prepared.RequiresPluginRestart && configOverride is null)
                return Finish(BuildStatus(appId, "restart-required",
                    "SLSsteam plugins were enabled. Restart Steam with SLSsteam before installing.") with
                {
                    Diagnostics = NativeInstallDiagnostics.ForAttempt(
                        appId, "Plugin activation pending Steam restart", prepared, lua, steam)
                });

            if (prepared.ConfigChanged && configOverride is null)
            {
                Save(BuildStatus(appId, "running", "Syncing Steam integration…"));
                if (slsLogPosition is long position)
                {
                    // The notification is a useful fast acknowledgment, not an API
                    // guarantee: SLSsteam allows users to disable notification logs.
                    await SlsConfigReloadProbe.WaitAsync(position, ct,
                        timeout: TimeSpan.FromSeconds(2));
                }
                else
                    await Task.Delay(TimeSpan.FromMilliseconds(750), ct);
            }

            string? steamRoot = steam.EffectivePath;
            long logPosition = SteamInstallFailureLog.Snapshot(steamRoot);
            commandSender ??= command => SlsSteamPipe.Send(command, pipeOverride);
            commandSender(SlsSteamPipe.InstallCommand(appId));

            Save(BuildStatus(appId, "running", "Install command sent. Waiting for Steam…"));
            stateReader ??= id => new SteamLibraryService(steam).EnumerateTracked()
                .FirstOrDefault(entry => entry.AppId == id)?.State;

            TimeSpan window = verificationWindow ?? TimeSpan.FromSeconds(30);
            DateTimeOffset until = DateTimeOffset.UtcNow + window;
            do
            {
                ct.ThrowIfCancellationRequested();
                var state = stateReader(appId);
                if (state == SteamLibraryService.InstallState.Installed)
                    return Finish(BuildStatus(appId, "installed",
                        "Game installed."));
                if (state is SteamLibraryService.InstallState.Downloading or
                    SteamLibraryService.InstallState.Staging)
                    return Finish(BuildStatus(appId, "started",
                        "Steam download started."));
                string? steamError = SteamInstallFailureLog.ReadFailure(steamRoot, appId, logPosition);
                if (steamError is not null)
                    return Finish(BuildStatus(appId, "failed",
                        "Steam error: " + steamError) with
                    {
                        Diagnostics = NativeInstallDiagnostics.ForAttempt(
                            appId, steamError, prepared, lua, steam)
                    });
                if (DateTimeOffset.UtcNow >= until) break;
                await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
            } while (true);

            return Finish(BuildStatus(appId, "unconfirmed",
                "No Steam download detected.") with
            {
                Diagnostics = NativeInstallDiagnostics.ForAttempt(
                    appId, "No Steam confirmation or failure recorded", prepared, lua, steam)
            });
        }
        catch (OperationCanceledException)
        {
            return Finish(BuildStatus(appId, "failed", "Installation request was cancelled."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            ArgumentException or InvalidDataException or PlatformNotSupportedException)
        {
            return Finish(BuildStatus(appId, "failed", "Native Steam installation failed: " +
                Redact(ex.Message)));
        }
    }

    private static Status Finish(Status status)
    {
        Save(status);
        return status;
    }

    internal static string RequestUninstall(long appId, string? pipeOverride = null,
        Action<string>? commandSender = null)
    {
        if (appId is <= 0 or > uint.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(appId));
        if (SteamSessionPreflight.Inspect() != SteamSessionPreflight.HookState.Loaded &&
            commandSender is null)
            throw new IOException("SLSsteam is not loaded in the running Steam session.");
        commandSender ??= command => SlsSteamPipe.Send(command, pipeOverride);
        commandSender(SlsSteamPipe.UninstallCommand(appId));
        return "Sent uninstall request to SLSsteam. Check Steam Downloads and Library for the result. Imported Lua remains available.";
    }

    private static string Redact(string message)
    {
        string value = System.Text.RegularExpressions.Regex.Replace(message,
            @"(?i)\b(token|api[_ -]?key|password|secret|authorization)\s*[:=]\s*\S+",
            "$1=[redacted]");
        return value.Length > 280 ? value[..280] + "…" : value;
    }
}
