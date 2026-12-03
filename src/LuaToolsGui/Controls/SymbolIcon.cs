using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace LuaToolsGui.Controls;

/// <summary>
/// Renders a Fluent icon glyph (Segoe-Fluent-style codepoint) as text. Replaces WPF-UI's SymbolIcon.
/// FontFamily resolves through the normal fallback chain, so bundling a Fluent icon font later (or
/// installing one system-wide) makes the glyphs crisp without any code change.
/// </summary>
public class SymbolIcon : TextBlock
{
    public static readonly StyledProperty<string> GlyphProperty =
        AvaloniaProperty.Register<SymbolIcon, string>(nameof(Glyph));

    public SymbolIcon()
    {
        FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets, FluentSystemIcons-Regular");
        FontSize = 16;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        ClipToBounds = false;
    }

    public string Glyph
    {
        get => GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == GlyphProperty)
            Text = change.GetNewValue<string>() ?? "";
    }
}