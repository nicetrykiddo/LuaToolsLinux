using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class OverlayGameEditingTests
{
    [Fact]
    public void SaveRenameAndEditDepotAndProtectActiveBuild()
    {
        string root = Directory.CreateTempSubdirectory("luatools-overlay-edit-").FullName;
        try
        {
            string lua = Directory.CreateDirectory(Path.Combine(root, "lua")).FullName;
            string file = Path.Combine(lua, "100.lua");
            File.WriteAllText(file, "addappid(100)\naddappid(101, 1, \"abc\")\n--setManifestid(101, \"999\")\n");
            var vault = new LuaVault(() => lua, Path.Combine(root, "vault"));
            Assert.Equal("Saved build preset.", OverlayGameEditing.SavePreset(vault, 100, "Test"));
            var variant = Assert.Single(vault.GetVariants(100));
            Assert.Equal("Saved build renamed.",
                OverlayGameEditing.RenameBuild(vault, 100, variant.Hash, "Renamed"));
            Assert.Equal("Renamed", Assert.Single(vault.GetVariants(100)).Label);
            Assert.Equal("The active build cannot be deleted. Switch builds first.",
                OverlayGameEditing.DeleteBuild(vault, 100, variant.Hash));
            Assert.Equal("Depot setting saved. Restart Steam to apply it.",
                OverlayGameEditing.ChangeDepot(vault, 100, 101, "pin"));
            Assert.Contains("setManifestid(101", File.ReadAllText(file));
            Assert.Equal("Saved build removed.",
                OverlayGameEditing.DeleteBuild(vault, 100, variant.Hash));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void InvalidDepotCannotModifyLua()
    {
        string root = Directory.CreateTempSubdirectory("luatools-overlay-depot-").FullName;
        try
        {
            string path = Path.Combine(root, "100.lua");
            const string original = "addappid(100)\naddappid(101, 1, \"abc\")\n";
            File.WriteAllText(path, original);
            var vault = new LuaVault(() => root, Path.Combine(root, "vault"));
            Assert.Equal("Invalid depot.", OverlayGameEditing.ChangeDepot(vault, 100, 100, "disable"));
            Assert.Equal("That depot setting is not present in the current Lua.",
                OverlayGameEditing.ChangeDepot(vault, 100, 200, "disable"));
            Assert.Equal(original, File.ReadAllText(path));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
