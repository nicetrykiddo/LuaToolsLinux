using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class DonateKeysSecurityTests
{
    [Theory]
    [InlineData("https://example.com/donatekeys/send", true)]
    [InlineData("http://167.235.229.108/donatekeys/send", false)]
    [InlineData("http://localhost/donatekeys/send", false)]
    [InlineData("https://user:pass@example.com/donatekeys/send", false)]
    [InlineData("ftp://example.com", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData(null, false)]
    public void DepotKeysAreOnlyDonatedOverAuthenticatedTls(
        string? url, bool secure)
    {
        Assert.Equal(secure, DonateKeysService.IsSecureDonationEndpoint(url));
    }

    [Fact]
    public void CurrentBackendCannotReceiveSteamDepotKeysOverPlainHttp()
    {
        Assert.False(DonateKeysService.HasSecureDonationEndpoint);
    }

    [Fact]
    public void NewProfilesNeverDonateKeysWithoutExplicitConsent()
    {
        string root = Directory.CreateTempSubdirectory("luatools-donation-consent-").FullName;
        try
        {
            var settings = new SettingsService(root);
            Assert.False(settings.DonateKeys);
            settings.DonateKeys = true;
            Assert.True(new SettingsService(root).DonateKeys);
            settings.DonateKeys = false;
            Assert.False(new SettingsService(root).DonateKeys);
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
