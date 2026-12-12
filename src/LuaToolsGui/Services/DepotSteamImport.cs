using System.IO;

namespace LuaToolsGui.Services;

/// <summary>
/// Reuse a completed depot download in Steam's own registered game folder.
/// This never manufactures appmanifests, licenses, or an "installed" state:
/// Steam still owns registration, download validation, and launching.
/// </summary>
internal static class DepotSteamImport
{
    internal sealed record ImportResult(string Destination, int Moved, int Existing);

    internal static string ResolveDestination(SteamLibraryService library, long appId)
    {
        if (appId is <= 0 or > uint.MaxValue)
            throw new InvalidOperationException("Invalid Steam App ID.");

        var matches = library.EnumerateTracked().Where(game => game.AppId == appId)
            .Take(2).ToArray();
        if (matches.Length == 0)
            throw new InvalidOperationException(
                "Steam has not registered an install location for this game. Start its Steam download once, then use Install to Steam again.");
        if (matches.Length != 1)
            throw new InvalidOperationException(
                "Steam reports this game in more than one library. Resolve the duplicate installation before importing.");
        if (matches[0].State == SteamLibraryService.InstallState.Installed)
            throw new InvalidOperationException(
                "Steam already reports this game installed. Use Steam's Verify integrity of game files instead.");
        return matches[0].InstallDir;
    }

    /// <summary>
    /// Move only ordinary game files, never DepotDownloader's metadata.
    /// Preflight ALL paths and existing-file conflicts before changing anything.
    /// Only invoke while Steam is fully stopped. A failed move rolls back files
    /// moved by this operation, without modifying any pre-existing Steam files.
    /// </summary>
    internal static ImportResult MoveFiles(string sourceFolder, string destinationFolder)
    {
        if (string.IsNullOrWhiteSpace(sourceFolder) || string.IsNullOrWhiteSpace(destinationFolder))
            throw new InvalidOperationException("Missing depot source or Steam destination.");
        string source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceFolder));
        string target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destinationFolder));

        if (!Directory.Exists(Path.Combine(source, ".DepotDownloader")))
            throw new InvalidOperationException("This folder has no completed LuaTools depot-download marker.");
        if (IsInside(source, target) || IsInside(target, source) ||
            string.Equals(source, target, PathComparison))
            throw new InvalidOperationException("The source and Steam destination must be separate folders.");
        EnsureNoLinks(source);
        EnsureNoLinks(target);

        var pending = new List<(string From, string To)>();
        var stack = new Stack<string>();
        stack.Push(source);
        int existing = 0;
        while (stack.Count > 0)
        {
            string current = stack.Pop();
            foreach (string entry in Directory.EnumerateFileSystemEntries(current))
            {
                if (current == source && Path.GetFileName(entry) == ".DepotDownloader") continue;
                FileAttributes attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("The depot folder contains a symbolic link. Import stopped without changing files.");
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    stack.Push(entry);
                    continue;
                }

                string relative = Path.GetRelativePath(source, entry);
                string dest = Path.GetFullPath(Path.Combine(target, relative));
                if (!IsInside(dest, target))
                    throw new InvalidOperationException("Unsafe depot file path.");
                EnsureNoLinks(Path.GetDirectoryName(dest)!);
                if (Directory.Exists(dest))
                    throw new InvalidOperationException("A Steam directory conflicts with a downloaded file: " + relative);
                if (File.Exists(dest))
                {
                    // Do not overwrite any Steam file, even if its size appears to match.
                    existing++;
                    continue;
                }
                pending.Add((entry, dest));
            }
        }
        if (pending.Count == 0 && existing == 0)
            throw new InvalidOperationException("No downloaded game files were found.");

        var moved = new List<(string From, string To)>();
        try
        {
            foreach (var file in pending)
            {
                // Steam is stopped, but another program might still create a path.
                EnsureNoLinks(Path.GetDirectoryName(file.To)!);
                Directory.CreateDirectory(Path.GetDirectoryName(file.To)!);
                File.Move(file.From, file.To, overwrite: false);
                moved.Add(file);
            }
        }
        catch
        {
            // Preserve the downloaded payload if a transfer is interrupted.
            foreach (var file in Enumerable.Reverse(moved))
            {
                try { File.Move(file.To, file.From, overwrite: false); }
                catch { /* Keep both locations intact; never delete the only copy. */ }
            }
            throw;
        }
        return new ImportResult(target, moved.Count, existing);
    }

    private static StringComparison PathComparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static bool IsInside(string candidate, string root) =>
        candidate.StartsWith(root + Path.DirectorySeparatorChar, PathComparison);

    private static void EnsureNoLinks(string path)
    {
        string full = Path.GetFullPath(path);
        string? parent = full;
        while (parent is not null)
        {
            if (File.Exists(parent) || Directory.Exists(parent))
            {
                if ((File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException(
                        "Symbolic links in the Steam/depot path require manual review. No files were moved.");
            }
            string? next = Path.GetDirectoryName(parent);
            if (next is null || next == parent) break;
            parent = next;
        }
    }
}
