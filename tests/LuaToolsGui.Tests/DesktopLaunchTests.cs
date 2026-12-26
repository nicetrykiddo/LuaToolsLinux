using Avalonia;
using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class DesktopLaunchTests
{
    [Theory]
    [InlineData(true, null, X11RenderingMode.Software)]
    [InlineData(false, null, X11RenderingMode.Glx)]
    [InlineData(true, "glx", X11RenderingMode.Glx)]
    [InlineData(false, "software", X11RenderingMode.Software)]
    public void RendererAlwaysHasSoftwareFallback(bool nvidia, string? value, X11RenderingMode first)
    {
        var modes = Program.LinuxRenderingModes(nvidia, value);
        Assert.Equal(first, modes[0]);
        Assert.Equal(X11RenderingMode.Software, modes[^1]);
    }

    [Fact]
    public void RepeatedClicksRestoreOnceWithoutLosingGameLink()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string link = Path.Combine(dir.FullName, "protocol_url.tmp");
            File.WriteAllText(link, "luatools://manage/480");
            ProtocolService.RequestActivation(dir.FullName);
            ProtocolService.RequestActivation(dir.FullName);
            Assert.True(ProtocolService.TakeActivation(dir.FullName));
            Assert.False(ProtocolService.TakeActivation(dir.FullName));
            Assert.Equal("luatools://manage/480", File.ReadAllText(link));
        }
        finally { dir.Delete(true); }
    }
}
