using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace LuaToolsGui.Services;

/// <summary>Optional save manager integration, independent of Steam hooks and game installation.
/// Use Ludusavi's existing configuration and conflict handling; never force a restore or upload.</summary>
internal static class SaveBackupTool
{
    internal const string FlatpakId = "com.github.mtkennerly.ludusavi";

    internal sealed record Tool(string Executable, string[] Prefix);
    internal sealed record Result(int ExitCode, string StandardOutput, string StandardError)
    {
        internal string Output => (StandardOutput + "\n" + StandardError).Trim();
    }

    internal static Tool? FindNative()
    {
        var search = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Concat(["/usr/bin", "/usr/local/bin"]);
        foreach (var directory in search)
        {
            if (!Path.IsPathFullyQualified(directory)) continue;
            string path = Path.Combine(directory, "ludusavi");
            if (File.Exists(path) && (!OperatingSystem.IsLinux() ||
                (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute |
                                               UnixFileMode.OtherExecute)) != 0))
                return new Tool(path, []);
        }
        return null;
    }

    internal static async Task<Tool?> DetectAsync(CancellationToken ct = default)
    {
        if (!OperatingSystem.IsLinux()) return null;
        if (FindNative() is { } native) return native;
        if (!File.Exists("/usr/bin/flatpak")) return null;
        var check = await RunAsync(new Tool("/usr/bin/flatpak", []), ["info", FlatpakId], ct);
        return check.ExitCode == 0 ? new Tool("/usr/bin/flatpak", ["run", FlatpakId]) : null;
    }

    internal static string[] BackupArguments(string title, bool preview, bool cloud)
    {
        title = ValidateTitle(title);
        var args = new List<string> { "backup", preview ? "--preview" : "--gui",
            cloud && !preview ? "--cloud-sync" : "--no-cloud-sync" };
        args.Add(preview ? "--api" : "--ask-downgrade");
        args.Add("--");
        args.Add(title);
        return args.ToArray();
    }

    internal static string[] LookupArguments(long appId, string fallbackTitle)
    {
        var args = new List<string> { "find", "--backup", "--api", "--steam-id",
            appId.ToString(CultureInfo.InvariantCulture) };
        if (IsValidTitle(fallbackTitle))
        {
            args.Add("--");
            args.Add(fallbackTitle);
        }
        return args.ToArray();
    }

    internal static string? MatchedTitle(Result result)
    {
        if (result.ExitCode != 0) return null;
        using var json = ParseReport(result.StandardOutput);
        if (json is null || !TryObject(json.RootElement, "games", out var games)) return null;
        var titles = games.EnumerateObject();
        if (!titles.MoveNext()) return null;
        string title = titles.Current.Name;
        return !titles.MoveNext() && IsValidTitle(title) ? title : null;
    }

    internal static (bool? HasSaves, string Report) ReadPreview(Result result, string title)
    {
        if (result.ExitCode != 0) return (null, result.Output);
        using var json = ParseReport(result.StandardOutput);
        if (json is null || !TryObject(json.RootElement, "games", out var games))
            return (null, "Ludusavi returned an unreadable preview. Open the save manager for the full report.");
        if (!TryObject(games, title, out var game) ||
            !game.TryGetProperty("decision", out var decision) || decision.ValueKind != JsonValueKind.String ||
            !decision.ValueEquals("Processed"))
            return (false, result.StandardError);

        const int maxPaths = 100;
        var paths = new List<string>(maxPaths);
        int count = 0;
        foreach (string category in new[] { "files", "registry" })
        {
            if (!TryObject(game, category, out var entries)) continue;
            foreach (var entry in entries.EnumerateObject())
            {
                if (entry.Value.ValueKind != JsonValueKind.Object ||
                    (entry.Value.TryGetProperty("ignored", out var ignored) && ignored.ValueKind != JsonValueKind.False) ||
                    (entry.Value.TryGetProperty("failed", out var failed) && failed.ValueKind != JsonValueKind.False) ||
                    (entry.Value.TryGetProperty("change", out var change) && change.ValueKind == JsonValueKind.String &&
                        change.ValueEquals("Removed")))
                    continue;
                count++;
                if (paths.Count < maxPaths) paths.Add(entry.Name);
            }
        }
        if (count > maxPaths) paths.Add($"… and {count - maxPaths} more. Open the save manager for the full list.");
        if (!string.IsNullOrWhiteSpace(result.StandardError)) paths.Add(result.StandardError.Trim());
        return (count > 0, string.Join(Environment.NewLine, paths));
    }

    private static JsonDocument? ParseReport(string output)
    {
        try { return JsonDocument.Parse(output); }
        catch (JsonException) { return null; }
    }

    private static bool TryObject(JsonElement value, string property, out JsonElement child)
    {
        child = default;
        return value.ValueKind == JsonValueKind.Object && value.TryGetProperty(property, out child) &&
               child.ValueKind == JsonValueKind.Object;
    }

    private static string ValidateTitle(string title)
    {
        title = title.Trim();
        if (!IsValidTitle(title))
            throw new ArgumentException("Enter an exact game title.");
        return title;
    }

    private static bool IsValidTitle(string title) =>
        !string.IsNullOrWhiteSpace(title) && title.Length <= 300 && !title.StartsWith('-') && !title.Any(char.IsControl);

    internal static void OpenManager(Tool tool)
    {
        using var p = Process.Start(CreateStartInfo(tool, [], capture: false))
            ?? throw new InvalidOperationException("Could not open the save manager.");
    }

    internal static async Task<Result> RunAsync(Tool tool, string[] args, CancellationToken ct = default)
    {
        using var p = Process.Start(CreateStartInfo(tool, args, capture: true))
            ?? throw new InvalidOperationException("Could not start the save manager.");
        var stdout = ReadBoundedAsync(p.StandardOutput, args.Contains("--api", StringComparer.Ordinal) ? 2 * 1024 * 1024 : 64 * 1024);
        var stderr = ReadBoundedAsync(p.StandardError, 64 * 1024);
        try { await p.WaitForExitAsync(ct); }
        catch (OperationCanceledException)
        {
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
            await p.WaitForExitAsync();
            throw;
        }
        return new Result(p.ExitCode, await stdout, await stderr);
    }

    internal static ProcessStartInfo CreateStartInfo(Tool tool, string[] args, bool capture)
    {
        var info = new ProcessStartInfo(tool.Executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = capture,
            RedirectStandardError = capture,
            CreateNoWindow = capture,
        };
        foreach (string arg in tool.Prefix.Concat(args)) info.ArgumentList.Add(arg);
        return info;
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader, int limit)
    {
        var text = new StringBuilder();
        char[] buffer = new char[4096];
        bool truncated = false;
        int n;
        while ((n = await reader.ReadAsync(buffer.AsMemory())) != 0)
        {
            int keep = Math.Min(n, limit - text.Length);
            if (keep > 0) text.Append(buffer, 0, keep);
            if (keep < n) truncated = true;
        }
        if (truncated) text.Append("\n[Output truncated; review the full report in the save manager.]");
        return text.ToString();
    }
}
