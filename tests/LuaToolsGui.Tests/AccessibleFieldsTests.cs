using System.Xml.Linq;
using Xunit;
namespace LuaToolsGui.Tests;
public sealed class AccessibleFieldsTests
{
    [Theory]
    [InlineData("Download")]
    [InlineData("Manage")]
    [InlineData("Builds")]
    [InlineData("Settings")]
    public void TextAndSelectFieldsHaveAccessibleNames(string page)
    {
        string? dir = AppContext.BaseDirectory;
        string? root = null;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir,"src","LuaToolsGui","Views","HomeView.axaml")))
            { root = dir; break; }
            dir = Directory.GetParent(dir)?.FullName;
        }
        Assert.NotNull(root);
        var doc = XDocument.Load(Path.Combine(root!,"src","LuaToolsGui","Views",page+"View.axaml"));
        foreach (var field in doc.Descendants().Where(node =>
                     node.Name.LocalName is "TextBox" or "ComboBox"))
            Assert.True(field.Attributes().Any(a => a.Name.LocalName=="AutomationProperties.Name" &&
                !string.IsNullOrWhiteSpace(a.Value)),
                $"{page}: a {field.Name.LocalName} is missing an accessible name.");
    }
}
