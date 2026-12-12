using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using LuaToolsGui.Controls;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class FixNotesTests
{
    [Fact]
    public void LabeledWebLinkKeepsItsDestinationInWrappingSelectableText()
    {
        string url = "https://example.invalid/" + new string('a', 160);
        var notes = new FixNotes { Markdown = $"Read the [release notes]({url})." };
        var paragraph = Assert.IsType<SelectableTextBlock>(
            Assert.Single(Assert.IsType<StackPanel>(notes.Content).Children));

        Assert.Equal(TextWrapping.Wrap, paragraph.TextWrapping);
        Assert.NotNull(paragraph.Inlines);
        var runs = paragraph.Inlines.OfType<Run>();
        Assert.Equal($"Read the release notes ({url}).", string.Concat(runs.Select(run => run.Text)));
    }
}
