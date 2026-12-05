using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class OverlayAutoStartTests
{
    [Fact]
    public void PerUserSwitchOverridesPackagedDesktopStartup()
    {
        string root = Path.Combine(Path.GetTempPath(), "luatools-startup-" + Guid.NewGuid().ToString("N"));
        string packageEntry = Path.Combine(root, "system", "luatools-overlay.desktop");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(packageEntry)!);
            File.WriteAllText(packageEntry, "[Desktop Entry]\nExec=luatools-linux --overlay-service\n");
            Assert.True(OverlayAutoStart.IsEnabled(root, packageEntry));

            OverlayAutoStart.SetEnabled(false, root, packageEntry);
            Assert.True(OverlayAutoStart.IsDisabled(root));
            Assert.False(OverlayAutoStart.IsEnabled(root, packageEntry));

            OverlayAutoStart.SetEnabled(true, root, packageEntry);
            Assert.False(OverlayAutoStart.IsDisabled(root));
            Assert.True(OverlayAutoStart.IsEnabled(root, packageEntry));
            Assert.False(File.Exists(Path.Combine(root, "autostart", "luatools-overlay.desktop")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void OverlayRestartSelectorOnlyRecognizesOurHeadlessProcess()
    {
        Assert.True(OverlayAutoStart.IsOverlayCommandLine(
            ["/usr/lib/luatools-linux/LuaTools", "--overlay-service"]));
        Assert.True(OverlayAutoStart.IsOverlayCommandLine(
            ["dotnet", "/tmp/LuaTools.dll", "--overlay-service"]));
        Assert.True(OverlayAutoStart.IsOverlayCommandLine(
            ["/usr/bin/luatools-linux", "--overlay-service"]));
        Assert.False(OverlayAutoStart.IsOverlayCommandLine(
            ["/home/user/.local/share/Steam/ubuntu12_32/steam", "--overlay-service"]));
        Assert.False(OverlayAutoStart.IsOverlayCommandLine(
            ["/usr/lib/luatools-linux/LuaTools", "--doctor"]));
        Assert.False(OverlayAutoStart.IsOverlayCommandLine(
            ["bash", "-c", "luatools-linux --overlay-service"]));
        Assert.False(OverlayAutoStart.IsOverlayCommandLine(
            ["/usr/lib/luatools-linux/LuaTools", "--smoke-test"]));
    }

    [Fact]
    public void CannotEnableAbsentPackageEntry()
    {
        string root = Path.Combine(Path.GetTempPath(), "luatools-startup-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Throws<FileNotFoundException>(() => OverlayAutoStart.SetEnabled(true, root,
                Path.Combine(root, "missing.desktop")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}
