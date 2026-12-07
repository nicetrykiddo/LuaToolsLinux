using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class ReleaseCheckTests
{
    [Fact]
    public void NormalizesVersionComponents()
    {
        Assert.StartsWith("Installed version is not older", ReleaseCheck.Describe("v1.1.3", new Version(1, 1, 3, 0)));
        Assert.StartsWith("Installed version is not older", ReleaseCheck.Describe("v1.1.3.0", new Version(1, 1, 3)));
    }

    [Fact]
    public void ShowsAvailableUpdateWithoutInstalling()
    {
        Assert.StartsWith("Update available: v1.2.0", ReleaseCheck.Describe("v1.2.0", new Version(1, 1, 3)));
    }

    [Fact]
    public void PreReleaseTagShowsBetaUpdate()
    {
        Assert.StartsWith("Update available: v1.2.0-rc1",
            ReleaseCheck.Describe("v1.2.0-rc1", new Version(1, 1, 3)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("latest")]
    [InlineData("broken-rc1")]
    public void UnknownVersionIsNotReportedAsUpToDate(string? tag)
    {
        Assert.Contains("unsupported version", ReleaseCheck.Describe(tag, new Version(1, 1, 3)));
    }
}
