using LuaToolsGui.Platform;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class LinuxDesktopTests
{
    [Fact]
    public void ShowItemsSendsOneEscapedFileUriAndAnEmptyStartupId()
    {
        if (!OperatingSystem.IsLinux()) return;
        var request = LinuxPlatformService.RevealRequest("/tmp/commas, spaces/#50%?猫.lua");
        Assert.Equal("dbus-send", request.FileName);
        Assert.False(request.UseShellExecute);
        Assert.Contains("--print-reply", request.ArgumentList);
        Assert.Equal("array:string:file:///tmp/commas%2C%20spaces/%2350%25%3F%E7%8C%AB.lua",
            request.ArgumentList[^2]);
        Assert.Equal("string:", request.ArgumentList[^1]);
    }

    [Fact]
    public void ProtocolUsesTheEntryBelongingToTheRunningInstallation()
    {
        if (!OperatingSystem.IsLinux()) return;
        string root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string user = Directory.CreateDirectory(Path.Combine(root, "applications")).FullName;
            string system = Directory.CreateDirectory(Path.Combine(root, "system")).FullName;
            string portable = Path.Combine(root, "luatools-linux", "LuaTools");
            const string arch = "/usr/lib/luatools-linux/LuaTools";
            const string installed = "luatools-linux.desktop";
            string Select(string exe) => LinuxPlatformService.ProtocolDesktop("luatools", exe, user, system);
            File.WriteAllText(Path.Combine(system, installed), "");
            Assert.Equal(installed, Select(arch));
            Assert.Equal("luatools.desktop", Select(portable));
            File.WriteAllText(Path.Combine(user, installed), "");
            Assert.Equal(installed, Select(portable));
            Assert.Equal("luatools.desktop", Select(arch));
            Assert.Equal("luatools.desktop", Select("/tmp/dev/LuaTools"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
