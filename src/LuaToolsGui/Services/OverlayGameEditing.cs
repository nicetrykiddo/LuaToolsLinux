namespace LuaToolsGui.Services;

internal static class OverlayGameEditing
{
    internal static string SavePreset(LuaVault vault, long appId, string label)
    {
        if (appId is <= 0 or > uint.MaxValue) return "Invalid App ID.";
        string content = vault.ReadLiveText(appId);
        if (string.IsNullOrWhiteSpace(content)) return "No imported Lua is available.";
        if (label.Length > 80 || label.Any(char.IsControl))
            return "Preset name must contain at most 80 printable characters.";
        return vault.SaveText(appId, content, label.Trim()) is null
            ? "Could not save the preset." : "Saved build preset.";
    }

    internal static string RenameBuild(LuaVault vault, long appId, string hash, string label)
    {
        if (!ValidBuild(vault, appId, hash)) return "Saved build not found.";
        if (label.Length is < 1 or > 80 || label.Any(char.IsControl) ||
            string.IsNullOrWhiteSpace(label))
            return "Enter a name between 1 and 80 printable characters.";
        vault.Rename(appId, hash, label.Trim());
        return "Saved build renamed.";
    }

    internal static string DeleteBuild(LuaVault vault, long appId, string hash)
    {
        if (!ValidBuild(vault, appId, hash)) return "Saved build not found.";
        return vault.Delete(appId, hash)
            ? "Saved build removed."
            : "The active build cannot be deleted. Switch builds first.";
    }

    internal static string ChangeDepot(LuaVault vault, long appId, long depotId, string operation)
    {
        if (appId is <= 0 or > uint.MaxValue || depotId is <= 0 or > uint.MaxValue ||
            appId == depotId)
            return "Invalid depot.";
        string? path = vault.LivePath(appId);
        if (path is null || !File.Exists(path)) return "The Lua file is missing.";
        var parsed = LuaFileParser.Parse(path, appId);
        if (parsed is null) return "Could not parse the existing Lua file.";
        bool keyed = parsed.Entries.Concat(parsed.DisabledEntries).Any(e => e.Id == depotId && e.HasKey);
        bool pinned = parsed.ActivePins.ContainsKey(depotId);
        bool unpinned = parsed.CommentedPins.ContainsKey(depotId);
        bool enable = operation is "enable" or "disable";
        if (enable && !keyed || !enable && !(pinned || unpinned))
            return "That depot setting is not present in the current Lua.";
        if (operation is not ("enable" or "disable" or "pin" or "unpin"))
            return "Unsupported depot action.";
        string before = vault.ReadLiveText(appId);
        string after = operation switch
        {
            "enable" => LuaEditor.SetDepotEnabled(before, depotId, true),
            "disable" => LuaEditor.SetDepotEnabled(before, depotId, false),
            "pin" => LuaEditor.SetDepotLocked(before, depotId, true),
            _ => LuaEditor.SetDepotLocked(before, depotId, false)
        };
        if (before == after) return "Depot already has this setting.";
        if (vault.SaveText(appId, before, "Before depot change") is null)
            return "Could not save the original Lua. Nothing changed.";
        return vault.WriteLive(appId, after)
            ? "Depot setting saved. Restart Steam to apply it."
            : "Could not update the Lua. The previous version is saved.";
    }

    private static bool ValidBuild(LuaVault vault, long appId, string hash) =>
        appId is > 0 and <= uint.MaxValue && hash.Length == 64 &&
        hash.All(Uri.IsHexDigit) && vault.GetVariants(appId).Any(v =>
            v.Hash.Equals(hash, StringComparison.OrdinalIgnoreCase));
}
