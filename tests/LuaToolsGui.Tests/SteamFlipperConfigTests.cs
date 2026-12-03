using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SteamFlipperConfigTests
{
    [Theory]
    [InlineData("", "[diagnostics]\npopups = false\n")]
    [InlineData("[ui]\nenabled = true\n", "[ui]\nenabled = true\n[diagnostics]\npopups = false\n")]
    [InlineData("[diagnostics]\npopups = true\n[ui]\nenabled = true\n",
        "[diagnostics]\npopups = false\n[ui]\nenabled = true\n")]
    [InlineData("[diagnostics]\n[ui]\npopups = true\n",
        "[diagnostics]\npopups = false\n[ui]\npopups = true\n")]
    public void DisablesOnlyDiagnosticPopupsAndIsIdempotent(string before, string expected)
    {
        string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string config = Path.Combine(root, "steamflipper.toml");
            if (before.Length > 0) File.WriteAllText(config, before);
            SteamFlipperConfig.DisableDiagnosticPopups(root);
            Assert.Equal(expected, File.ReadAllText(config));
            SteamFlipperConfig.DisableDiagnosticPopups(root);
            Assert.Equal(expected, File.ReadAllText(config));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
