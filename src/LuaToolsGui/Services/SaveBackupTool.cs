using System.Diagnostics;
using System.Text;

namespace LuaToolsGui.Services;

/// <summary>Optional save manager integration, independent of Steam hooks and game installation.
/// Use Ludusavi's existing configuration and conflict handling; never force a restore or upload.</summary>
internal static class SaveBackupTool
{
    internal const string FlatpakId = "com.github.mtkennerly.ludusavi";

    internal sealed record Tool(string Executable, string[] Prefix);
    internal sealed record Result(int ExitCode, string Output);

    internal static Tool? FindNative() =>
        File.Exists("/usr/bin/ludusavi") ? new("/usr/bin/ludusavi", []) :
        File.Exists("/usr/local/bin/ludusavi") ? new("/usr/local/bin/ludusavi", []) : null;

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
        if (!preview) args.AddRange(["--ask-downgrade", "--full-limit", "5"]);
        args.Add("--");
        args.Add(title);
        return args.ToArray();
    }

    private static string ValidateTitle(string title)
    {
        title = title.Trim();
        if (title.Length == 0 || title.Length > 300 || title.StartsWith('-') || title.Any(char.IsControl))
            throw new ArgumentException("Enter an exact game title.");
        return title;
    }

    internal static void OpenManager(Tool tool)
    {
        using var p = Process.Start(CreateStartInfo(tool, [], capture: false))
            ?? throw new InvalidOperationException("Could not open the save manager.");
    }

    internal static async Task<Result> RunAsync(Tool tool, string[] args, CancellationToken ct = default)
    {
        using var p = Process.Start(CreateStartInfo(tool, args, capture: true))
            ?? throw new InvalidOperationException("Could not start the save manager.");
        var stdout = ReadBoundedAsync(p.StandardOutput);
        var stderr = ReadBoundedAsync(p.StandardError);
        try { await p.WaitForExitAsync(ct); }
        catch (OperationCanceledException)
        {
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
            await p.WaitForExitAsync();
            throw;
        }
        var output = (await stdout + "\n" + await stderr).Trim();
        return new Result(p.ExitCode, output);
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

    private static async Task<string> ReadBoundedAsync(StreamReader reader)
    {
        const int limit = 64 * 1024;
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
