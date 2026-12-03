using System.Text;
using System.Text.RegularExpressions;

namespace LuaToolsGui.Services;

/// <summary>Keep SteamFlipper's diagnostic log, but avoid its repeated Linux signature dialogs.</summary>
internal static class SteamFlipperConfig
{
    private static readonly Regex DiagnosticsHeader = new(
        @"(?im)^[ \t]*\[diagnostics\][ \t]*(?:\r?\n|$)", RegexOptions.CultureInvariant);
    private static readonly Regex PopupsSetting = new(
        @"(?im)^[ \t]*popups[ \t]*=[ \t]*[^\r\n]*(?:\r?\n|$)", RegexOptions.CultureInvariant);
    private static readonly Regex NextHeader = new(
        @"(?m)^[ \t]*\[[^\r\n]+\]", RegexOptions.CultureInvariant);

    public static void DisableDiagnosticPopups(string steamRoot)
    {
        string path = Path.Combine(steamRoot, "steamflipper.toml");
        string original = File.Exists(path) ? File.ReadAllText(path) : "";
        string newline = original.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string updated;
        var section = DiagnosticsHeader.Match(original);
        if (!section.Success)
        {
            updated = original + (original.Length > 0 && !original.EndsWith('\n') ? newline : "") +
                "[diagnostics]" + newline + "popups = false" + newline;
        }
        else
        {
            int start = section.Index + section.Length;
            var next = NextHeader.Match(original, start);
            int end = next.Success ? next.Index : original.Length;
            var setting = PopupsSetting.Match(original, start);
            if (setting.Success && setting.Index < end)
                updated = original[..setting.Index] + "popups = false" + newline + original[(setting.Index + setting.Length)..];
            else
                updated = original.Insert(start, "popups = false" + newline);
        }
        if (updated == original) return;
        using var bytes = new MemoryStream(Encoding.UTF8.GetBytes(updated));
        SafeFiles.WriteReplace(bytes, path, 1024 * 1024);
    }
}
