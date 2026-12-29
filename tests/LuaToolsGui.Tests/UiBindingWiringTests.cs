using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>Avalonia accepts unknown reflection bindings at compile time. Catch dead
/// buttons and stale property names before shipping a desktop build.</summary>
public sealed class UiBindingWiringTests
{
    public static IEnumerable<object[]> Screens()
    {
        yield return ["Home", typeof(HomeViewModel)];
        yield return ["Download", typeof(DownloadViewModel)];
        yield return ["Downloads", typeof(DownloadsViewModel)];
        yield return ["Mode", typeof(ModeViewModel)];
        yield return ["Onboarding", typeof(OnboardingViewModel)];
        yield return ["Plugin", typeof(PluginViewModel)];
        yield return ["Settings", typeof(SettingsViewModel)];
    }

    [Theory]
    [MemberData(nameof(Screens))]
    public void RootScreenBindingsResolveToViewModelMembers(string screen, Type viewModel)
    {
        string path = Path.Combine(FindRepoRoot(), "src", "LuaToolsGui",
            "Views", screen + "View.axaml");
        var document = XDocument.Load(path);
        foreach (var element in document.Descendants())
        {
            // Item templates have their own DataContext, so they must be validated
            // against item models instead of the root ViewModel.
            if (element.Ancestors().Any(e => e.Name.LocalName is
                "DataTemplate" or "ControlTemplate")) continue;
            foreach (var attribute in element.Attributes())
            {
                foreach (Match binding in Regex.Matches(attribute.Value,
                    @"\{Binding\s+([A-Za-z_][A-Za-z_0-9]*)\b"))
                {
                    string member = binding.Groups[1].Value;
                    Assert.True(viewModel.GetProperty(member,
                        BindingFlags.Instance | BindingFlags.Public) is not null,
                        $"{screen}View.axaml: '{member}' is not a public member of {viewModel.Name}.");
                }
            }
        }
    }

    // These pages use item-specific DataTemplates and a shared paging base VM.
    // Validate root-level buttons without confusing a tile's binding with the page VM.
    [Theory]
    [InlineData("Manage", typeof(ManageViewModel))]
    [InlineData("Builds", typeof(BuildsViewModel))]
    [InlineData("Fixes", typeof(FixesViewModel))]
    public void PrimaryWorkflowButtonsAreBoundToLiveCommands(string screen, Type viewModel)
    {
        string path = Path.Combine(FindRepoRoot(), "src", "LuaToolsGui",
            "Views", screen + "View.axaml");
        var document = XDocument.Load(path);
        foreach (var element in document.Descendants())
        {
            if (element.Ancestors().Any(e => e.Name.LocalName is
                "DataTemplate" or "ControlTemplate")) continue;
            if (element.Ancestors().Any(e => e.Attributes().Any(a =>
                a.Name.LocalName == "DataContext" && a.Value.StartsWith("{Binding", StringComparison.Ordinal))))
                continue;
            foreach (var attr in element.Attributes().Where(a => a.Name.LocalName == "Command"))
            {
                var match = Regex.Match(attr.Value, @"^\{Binding\s+([A-Za-z_][A-Za-z_0-9]*)");
                if (!match.Success || match.Groups[1].Value == "DataContext") continue;
                string command = match.Groups[1].Value;
                Assert.NotNull(viewModel.GetProperty(command, BindingFlags.Instance | BindingFlags.Public));
            }
        }
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "src", "LuaToolsGui",
                    "Views", "HomeView.axaml"))) return current.FullName;
            current = current.Parent;
        }
        throw new DirectoryNotFoundException("Cannot locate LuaToolsLinux checkout for UI binding checks.");
    }
}
