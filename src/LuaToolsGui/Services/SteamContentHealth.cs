using System.Globalization;
using System.IO;

namespace LuaToolsGui.Services;

/// <summary>
/// Steam's content log is the authority for which depots were actually mounted.
/// Catalog depot sizes and a successful install API call are not proof that game
/// files were delivered. This reader only reports completed zero-depot updates.
/// </summary>
internal static class SteamContentHealth
{
    internal static string? Diagnose(IEnumerable<string> lines, long appId)
    {
        if (appId is <= 0 or > uint.MaxValue) return null;
        string app = "AppID " + appId.ToString(CultureInfo.InvariantCulture) + " ";
        bool? lastCompletedHadNoDepots = null;
        bool ownershipDenied = false;

        foreach (string line in lines)
        {
            if (!line.Contains(app, StringComparison.Ordinal)) continue;
            // A newer download may be in progress. Do not keep showing an
            // old zero-depot failure while Steam is attempting a fresh install.
            if (line.Contains("App update changed : Running Update,Downloading",
                    StringComparison.OrdinalIgnoreCase) ||
                line.Contains("state changed : Update Required,Update Queued,Update Running",
                    StringComparison.OrdinalIgnoreCase))
            {
                lastCompletedHadNoDepots = null;
                ownershipDenied = false;
            }
            if (line.Contains("failed to update ownership ticket (Access Denied)",
                    StringComparison.OrdinalIgnoreCase))
                ownershipDenied = true;
            const string finish = "finished update, ";
            int start = line.IndexOf(finish, StringComparison.OrdinalIgnoreCase);
            if (start < 0) continue;
            int countStart = start + finish.Length;
            int countEnd = countStart;
            while (countEnd < line.Length && char.IsAsciiDigit(line[countEnd])) countEnd++;
            if (countEnd == countStart ||
                !line.AsSpan(countEnd).StartsWith(" mounted depots", StringComparison.OrdinalIgnoreCase))
                continue;
            if (int.TryParse(line.AsSpan(countStart, countEnd - countStart),
                    NumberStyles.None, CultureInfo.InvariantCulture, out int depots))
                lastCompletedHadNoDepots = depots == 0;
        }

        if (lastCompletedHadNoDepots != true) return null;
        return "Steam's last recorded update mounted 0 game depots. Listed depot sizes are metadata, " +
               "not downloaded files. " +
               (ownershipDenied
                   ? "Steam also logged an ownership-ticket Access Denied error. " +
                     "Check that this Steam account has access to the required game content."
                   : "Check Steam Downloads and content_log.txt for depot or entitlement errors.");
    }

    internal static string? Diagnose(string? steamRoot, long appId)
    {
        if (steamRoot is null) return null;
        string log = Path.Combine(steamRoot, "logs", "content_log.txt");
        try
        {
            if (!File.Exists(log)) return null;
            // Bound disk I/O even when Steam has kept years of download logs.
            using var file = new FileStream(log, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            const long limit = 2 * 1024 * 1024;
            bool partial = file.Length > limit;
            if (partial) file.Seek(-limit, SeekOrigin.End);
            using var reader = new StreamReader(file);
            if (partial) reader.ReadLine(); // discard incomplete first line
            IEnumerable<string> ReadRemaining()
            {
                string? line;
                while ((line = reader.ReadLine()) is not null)
                    yield return line;
            }
            return Diagnose(ReadRemaining(), appId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // This diagnostic must not break the real app.
        }
    }
}
