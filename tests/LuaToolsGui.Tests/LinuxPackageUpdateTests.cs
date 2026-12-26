using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class LinuxPackageUpdateTests
{
    [Theory]
    [InlineData("20261112130346-1", "20261202213223", true)]
    [InlineData("20261112130346.r12.gc6d14dd-1", "20261220135540", true)]
    [InlineData("20261112130346.r25.gab6ea9d-1", "20261220135540", true)]
    [InlineData("20261202213223-1", "20261202213223", false)]
    [InlineData("20261202213223-2", "20261112130346", false)]
    [InlineData("something-1", "20261202213223", false)]
    [InlineData("20261112130346-1", "not-a-release", false)]
    public void OnlyNewerUpstreamSlsVersionsAreOffered(string installed, string latest, bool expected)
    {
        Assert.Equal(expected, LinuxPackageUpdateService.IsSlsNewer(installed, latest));
    }

    [Theory]
    [InlineData("20261112130346.r25.gab6ea9d-1", "ab6ea9dc015c53dfe1860d19c1b69468a9ebed62", true)]
    [InlineData("20261112130346.r12.gc6d14dd-1", "ab6ea9dc015c53dfe1860d19c1b69468a9ebed62", false)]
    [InlineData("20261220135540-1", "ab6ea9dc015c53dfe1860d19c1b69468a9ebed62", false)]
    [InlineData("20261112130346.r25.gnotasha-1", "ab6ea9dc015c53dfe1860d19c1b69468a9ebed62", false)]
    public void RecognizesPublishedGitBuildAlreadyInstalled(string installed, string releaseSha, bool expected)
    {
        Assert.Equal(expected, LinuxPackageUpdateService.MatchesSlsGitCommit(installed, releaseSha));
    }

    [Theory]
    [InlineData("sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", true)]
    [InlineData("sha256:zz23456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", false)]
    [InlineData("sha1:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void AutoInstallingUpstreamRequiresAdvertisedSha256(string? digest, bool expected)
    {
        Assert.Equal(expected, LinuxPackageUpdateService.IsValidSha256Digest(digest));
    }
}
