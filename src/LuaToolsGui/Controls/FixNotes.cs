using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MediaInline = Avalonia.Controls.Documents.Inline;
using MediaRun = Avalonia.Controls.Documents.Run;

namespace LuaToolsGui.Controls;

/// <summary>Renders catalog notes as wrapping, selectable text using native controls.</summary>
public sealed class FixNotes : ContentControl
{
    public static readonly StyledProperty<string?> MarkdownProperty =
        AvaloniaProperty.Register<FixNotes, string?>(nameof(Markdown));

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().DisableHtml().Build();

    public string? Markdown
    {
        get => GetValue(MarkdownProperty);
        set => SetValue(MarkdownProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MarkdownProperty)
            Content = string.IsNullOrWhiteSpace(Markdown) ? null : RenderBlocks(Markdig.Markdown.Parse(Markdown, Pipeline));
    }

    private static StackPanel RenderBlocks(ContainerBlock blocks)
    {
        var panel = new StackPanel { Spacing = 8 };
        foreach (var block in blocks)
        {
            Control? item = block switch
            {
                HeadingBlock heading => RenderText(heading.Inline, Math.Max(14, 19 - heading.Level), FontWeight.SemiBold),
                ParagraphBlock paragraph => RenderText(paragraph.Inline, 14, FontWeight.Normal),
                ListBlock list => RenderList(list),
                CodeBlock code => new SelectableTextBlock
                {
                    Text = code.Lines.ToString(),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13,
                    FontFamily = FontFamily.Parse("monospace")
                },
                ContainerBlock container => RenderBlocks(container),
                _ => null
            };
            if (item is not null) panel.Children.Add(item);
        }
        return panel;
    }

    private static StackPanel RenderList(ListBlock list)
    {
        var panel = new StackPanel { Spacing = 4 };
        int number = int.TryParse(list.OrderedStart, out int start) ? start : 1;
        foreach (var item in list.OfType<ListItemBlock>())
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            row.Children.Add(new TextBlock { Text = list.IsOrdered ? $"{number++}." : "•", FontSize = 14, Margin = new Thickness(0, 0, 8, 0) });
            var text = RenderBlocks(item);
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            panel.Children.Add(row);
        }
        return panel;
    }

    private static SelectableTextBlock RenderText(ContainerInline? content, double size, FontWeight weight)
    {
        var text = new SelectableTextBlock
        {
            FontSize = size,
            FontWeight = weight,
            LineHeight = size + 6,
            TextWrapping = TextWrapping.Wrap
        };
        foreach (var inline in RenderInlines(content, weight, FontStyle.Normal))
            text.Inlines!.Add(inline);
        return text;
    }

    private static IEnumerable<MediaInline> RenderInlines(ContainerInline? container, FontWeight weight, FontStyle style)
    {
        for (var inline = container?.FirstChild; inline is not null; inline = inline.NextSibling)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    yield return new MediaRun(literal.Content.ToString()) { FontWeight = weight, FontStyle = style };
                    break;
                case CodeInline code:
                    yield return new MediaRun(code.Content) { FontFamily = FontFamily.Parse("monospace") };
                    break;
                case HtmlEntityInline entity:
                    yield return new MediaRun(entity.Transcoded.ToString()) { FontWeight = weight, FontStyle = style };
                    break;
                case LineBreakInline lineBreak:
                    yield return new MediaRun(lineBreak.IsHard ? "\n" : " ");
                    break;
                case AutolinkInline autoLink:
                    yield return new MediaRun(autoLink.Url);
                    break;
                case LinkInline { IsImage: false } link:
                    var label = RenderInlines(link, weight, style).ToList();
                    foreach (var child in label)
                        yield return child;
                    if (Uri.TryCreate(link.Url, UriKind.Absolute, out var target) &&
                        target.Scheme is "https" or "http" &&
                        string.Concat(label.OfType<MediaRun>().Select(run => run.Text)) != link.Url)
                        yield return new MediaRun($" ({link.Url})");
                    break;
                case EmphasisInline emphasis:
                    foreach (var child in RenderInlines(emphasis,
                                 emphasis.DelimiterCount > 1 ? FontWeight.SemiBold : weight,
                                 emphasis.DelimiterCount == 1 ? FontStyle.Italic : style))
                        yield return child;
                    break;
                case ContainerInline children:
                    foreach (var child in RenderInlines(children, weight, style))
                        yield return child;
                    break;
            }
        }
    }
}
