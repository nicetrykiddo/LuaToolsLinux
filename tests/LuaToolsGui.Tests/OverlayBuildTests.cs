using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class OverlayBuildTests
{
    [Fact]
    public void SwitchingToTheDefaultBuildKeepsUnsavedLuaAndDoesNotDeleteTheTarget()
    {
        string root = Directory.CreateTempSubdirectory("luatools-build-test-").FullName;
        try
        {
            var vault = new LuaVault(() => root, Path.Combine(root, "vault"));
            const long id = 100;
            string live = Path.Combine(root, "100.lua");
            File.WriteAllText(live, "addappid(100)\n");
            vault.SyncDefaultFromLive(id);
            var previous = Assert.Single(vault.GetVariants(id));
            const string working = "addappid(100)\n-- unsaved changes\n";
            File.WriteAllText(live, working);
            Assert.True(vault.Apply(id, previous));
            Assert.Equal("addappid(100)\n", File.ReadAllText(live));
            Assert.Contains(vault.GetVariants(id), build => build.Hash == LuaVault.HashText(working));
            Assert.Contains(vault.GetVariants(id), build => build.Hash == previous.Hash);
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
