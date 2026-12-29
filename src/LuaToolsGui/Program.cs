using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using Avalonia;

namespace LuaToolsGui;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Contains("--overlay-service", StringComparer.Ordinal))
        {
            Services.OverlayAutoStart.TryRepairEnabledBrowserMarker();
            if (args.Contains("--steam-session", StringComparer.Ordinal))
                Services.SteamSessionLifetime.RunAsync().GetAwaiter().GetResult();
            else
                Services.StandaloneOverlay.RunAsync().GetAwaiter().GetResult();
            return;
        }
        if (args.Contains("--watch-steam", StringComparer.Ordinal))
        {
            Services.OverlayAutoStart.TryRepairEnabledBrowserMarker();
            Environment.ExitCode = Services.OverlayAutoStart.IsDisabled() ||
                Services.OverlayAutoStart.ActivateWatch() ? 0 : 1;
            return;
        }
        if (args.Contains("--setup-overlay", StringComparer.Ordinal))
        {
            Environment.ExitCode = Services.OverlaySetup.Run(Console.Out);
            return;
        }
        if (args.FirstOrDefault() == "--backup-saves")
        {
            if (args.Length != 2 || !uint.TryParse(args[1], out var id) || id == 0)
            {
                Console.Error.WriteLine("Usage: luatools-linux --backup-saves <Steam App ID>");
                Environment.ExitCode = 2;
                return;
            }
            try
            {
                var steam = new Services.SteamService(new Services.SettingsService(), new Platform.LinuxPlatformService());
                Console.WriteLine(Services.LocalSaveBackup.For(steam).WriteAsync(id, CancellationToken.None).GetAwaiter().GetResult());
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); Environment.ExitCode = 1; }
            return;
        }
        int doctorIndex = Array.IndexOf(args, "--doctor-app");
        if (doctorIndex >= 0)
        {
            if (doctorIndex + 1 >= args.Length ||
                !uint.TryParse(args[doctorIndex + 1], NumberStyles.None, CultureInfo.InvariantCulture, out uint appId) ||
                appId == 0)
            {
                Console.Error.WriteLine("Usage: luatools-linux --doctor-app <Steam App ID>");
                Environment.ExitCode = 2;
                return;
            }
            Services.LinuxDoctor.PrintApp(Console.Out, appId);
            return;
        }
        if (args.Contains("--doctor", StringComparer.Ordinal))
        {
            Services.LinuxDoctor.Print(Console.Out);
            return;
        }
        if (args.Contains("--repair-sls-config", StringComparer.Ordinal))
        {
            try
            {
                string path = Services.SlsConfig.ConfigPath;
                bool changed = Services.SlsYamlValidation.RepairFile(path);
                Console.WriteLine(changed
                    ? "SLSsteam config repaired and backed up. Restart Steam with SLSsteam."
                    : "SLSsteam config is valid. No changes made.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                or InvalidDataException)
            {
                Console.Error.WriteLine("SLSsteam config repair failed: " + ex.Message);
                Environment.ExitCode = 1;
            }
            return;
        }
        SmokeTest = args.Contains("--smoke-test", StringComparer.Ordinal);

        string? protocolUrl = null;
        bool startMinimized = false;
        bool trayLocked = false;
        if (args is { Length: > 0 })
        {
            foreach (var arg in args)
            {
                if (arg.StartsWith("luatools://", StringComparison.OrdinalIgnoreCase))
                {
                    protocolUrl = arg;
                }
                else if (arg.Equals("--minimized", StringComparison.OrdinalIgnoreCase))
                {
                    startMinimized = true;
                }
                else if (arg.Equals("--tray-locked", StringComparison.OrdinalIgnoreCase))
                {
                    trayLocked = true;
                }
            }
        }

        // Only one instance may run: two copies share the data dir (auth.dat, caches).
        using var single = new Mutex(initiallyOwned: true,
            SmokeTest ? "LuaToolsGui.SmokeInstance" : "LuaToolsGui.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            if (protocolUrl is not null)
                Services.ProtocolService.WritePending(protocolUrl);
            else if (OperatingSystem.IsLinux() && !startMinimized && !SmokeTest)
                Services.ProtocolService.RequestActivation();

            if (OperatingSystem.IsWindows() && !startMinimized)
            {
                try
                {
                    if (EventWaitHandle.TryOpenExisting(ShowWindowEventName, out var signal))
                    {
                        signal.Set();
                        signal.Dispose();
                    }
                }
                catch { }
            }

            if (OperatingSystem.IsWindows() && trayLocked)
            {
                try
                {
                    if (EventWaitHandle.TryOpenExisting(EnableTrayLockEventName, out var tl))
                    {
                        tl.Set();
                        tl.Dispose();
                    }
                }
                catch { }

                try
                {
                    if (EventWaitHandle.TryOpenExisting(RecheckUpdatesEventName, out var ru))
                    {
                        ru.Set();
                        ru.Dispose();
                    }
                }
                catch { }
            }
            return;
        }

        StartupUrl = protocolUrl;
        StartMinimized = startMinimized;
        SessionTrayLock = trayLocked;

        ApplyUiCulture();
        PrepareFontCache();
        if (!SmokeTest)
        {
            // Neither desktop MIME registration nor systemd should delay the first frame.
            _ = Task.Run(Services.ProtocolService.Register);
            _ = Task.Run(Services.OverlayAutoStart.StartIfEnabled);
        }

        if (OperatingSystem.IsWindows())
        {
            // Cross-process: a second instance signals this one to show the window / re-check.
            ShowWindowSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);
            EnableTrayLockSignal = new EventWaitHandle(false, EventResetMode.AutoReset, EnableTrayLockEventName);
            RecheckUpdatesSignal = new EventWaitHandle(false, EventResetMode.AutoReset, RecheckUpdatesEventName);
        }
        else
        {
            // Named EventWaitHandles are Windows-only. Signal delivery between instances is
            // best-effort on Linux (second instances are detected via the Mutex and exit quietly).
            ShowWindowSignal = new EventWaitHandle(false, EventResetMode.AutoReset);
            EnableTrayLockSignal = new EventWaitHandle(false, EventResetMode.AutoReset);
            RecheckUpdatesSignal = new EventWaitHandle(false, EventResetMode.AutoReset);
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        if (Application.Current is App app)
            app.ShutdownAsync().GetAwaiter().GetResult();
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new X11PlatformOptions
            {
                RenderingMode = LinuxRenderingModes(File.Exists("/sys/module/nvidia/version"),
                    Environment.GetEnvironmentVariable("LUATOOLS_RENDERER"))
            })
            .WithInterFont()
            .LogToTrace();

    // Avoid GLX driver and shader-cache startup costs on NVIDIA desktops.
    internal static X11RenderingMode[] LinuxRenderingModes(bool nvidia, string? preference) =>
        preference == "software" || (nvidia && preference != "glx")
            ? [X11RenderingMode.Software]
            : [X11RenderingMode.Glx, X11RenderingMode.Software];

    private const string ShowWindowEventName = "LuaToolsGui.ShowWindow";
    private const string EnableTrayLockEventName = "LuaToolsGui.EnableTrayLock";
    private const string RecheckUpdatesEventName = "LuaToolsGui.RecheckUpdates";

    internal static EventWaitHandle? ShowWindowSignal;
    internal static EventWaitHandle? EnableTrayLockSignal;
    internal static EventWaitHandle? RecheckUpdatesSignal;

    internal static string? StartupUrl;
    internal static bool StartMinimized;
    internal static bool SessionTrayLock;
    internal static bool SmokeTest;

    private static readonly string[] SupportedLanguages =
    [
        "en", "zh-Hans", "zh-Hant", "ja", "ko",
        "es", "es-419", "pt-BR", "pt-PT", "fr", "de", "it", "nl", "pl",
        "ru", "uk", "tr", "ar",
        "cs", "hu", "ro", "el", "bg", "th", "vi", "id", "da", "fi", "nb", "sv",
    ];

    private static void ApplyUiCulture()
    {
        try
        {
            string tag = ResolveLanguageTag();
            var culture = new CultureInfo(tag);

            CultureInfo.DefaultThreadCurrentUICulture = culture;
            CultureInfo.DefaultThreadCurrentCulture = culture;
            Thread.CurrentThread.CurrentUICulture = culture;
            Thread.CurrentThread.CurrentCulture = culture;
        }
        catch { }
    }

    private static void PrepareFontCache()
    {
        if (!OperatingSystem.IsLinux()) return;
        string? cacheRoot = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        if (string.IsNullOrWhiteSpace(cacheRoot) || !Path.IsPathFullyQualified(cacheRoot))
            cacheRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
        string fontCache = Path.Combine(cacheRoot, "fontconfig");
        try
        {
            if (Directory.Exists(fontCache) && Directory.EnumerateFiles(fontCache, "*.cache-*").Any()) return;
            // Some Linux fontconfig builds corrupt the process heap when the first cache build
            // happens concurrently with Avalonia's font initialization. Warm it in a child process.
            using var process = Process.Start(new ProcessStartInfo("fc-cache")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                ArgumentList = { "-f" },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (process is not null && !process.WaitForExit(10_000)) process.Kill(entireProcessTree: true);
        }
        catch { /* fontconfig tools are optional; let Avalonia report any remaining font failure */ }
    }

    private static string ResolveLanguageTag()
    {
        string? saved = ReadSavedLanguage();
        if (saved is not null && IsSupported(saved)) return saved;

        return MatchOsLanguage(CultureInfo.InstalledUICulture);
    }

    internal static string MatchOsLanguage(CultureInfo os)
    {
        if (IsSupported(os.Name)) return os.Name;

        string two = os.TwoLetterISOLanguageName;

        if (two == "zh")
        {
            if (os.Name.IndexOf("Hant", StringComparison.OrdinalIgnoreCase) >= 0) return "zh-Hant";
            if (os.Name.IndexOf("Hans", StringComparison.OrdinalIgnoreCase) >= 0) return "zh-Hans";
            return os.Name is "zh-TW" or "zh-HK" or "zh-MO" ? "zh-Hant" : "zh-Hans";
        }

        if (two == "pt") return "pt-PT";

        if (two == "es") return IsLatinAmericanSpanish(os.Name) ? "es-419" : "es";

        if (two is "nb" or "nn" or "no") return "nb";

        if (IsSupported(two)) return two;

        return "en";
    }

    private static bool IsLatinAmericanSpanish(string name) =>
        name.StartsWith("es-", StringComparison.OrdinalIgnoreCase) &&
        !name.Equals("es-ES", StringComparison.OrdinalIgnoreCase);

    private static bool IsSupported(string tag) =>
        SupportedLanguages.Contains(tag, StringComparer.OrdinalIgnoreCase);

    private static string? ReadSavedLanguage()
    {
        try
        {
            string path = Path.Combine(
                global::LuaToolsGui.Services.AppPaths.ConfigRoot,
                "LuaToolsGui", "settings.json");
            if (!File.Exists(path)) return null;

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("Language", out var el) && el.ValueKind == JsonValueKind.String)
            {
                string? v = el.GetString();
                return string.IsNullOrWhiteSpace(v) ? null : v;
            }
        }
        catch { }
        return null;
    }
}
