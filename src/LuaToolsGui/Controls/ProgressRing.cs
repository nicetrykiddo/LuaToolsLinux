using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace LuaToolsGui.Controls;

/// <summary>
/// Indeterminate circular busy indicator. Replaces WPF-UI's ProgressRing, which Avalonia does not
/// ship. Renders a rotating arc; <see cref="IsActive"/> drives the rotation (defaults to on, since the
/// original ProgressRing was always indeterminate).
/// </summary>
public sealed class ProgressRing : Control
{
    public static readonly StyledProperty<bool> IsActiveProperty =
        AvaloniaProperty.Register<ProgressRing, bool>(nameof(IsActive), defaultValue: true);

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<ProgressRing, double>(nameof(StrokeThickness), defaultValue: 2);

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<ProgressRing, IBrush?>(nameof(Foreground));

    private readonly DispatcherTimer _timer;
    private double _angle;

    public ProgressRing()
    {
        Width = 24;
        Height = 24;
        Foreground = new SolidColorBrush(Color.Parse("#4FC1FF"));
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += (_, _) => { _angle = (_angle + 6) % 360; InvalidateVisual(); };
    }

    public bool IsActive
    {
        get => GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public double StrokeThickness
    {
        get => GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    static ProgressRing()
    {
        AffectsRender<ProgressRing>(IsActiveProperty, ForegroundProperty, StrokeThicknessProperty);
        AffectsMeasure<ProgressRing>(StrokeThicknessProperty);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (IsActive) _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsActiveProperty)
        {
            if (IsActive) _timer.Start();
            else _timer.Stop();
        }
    }

    public override void Render(DrawingContext dc)
    {
        double r = (Math.Min(Bounds.Width, Bounds.Height) - StrokeThickness) / 2;
        if (r <= 0) return;
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);

        // Faint full circle behind the moving arc, like the classic spinner.
        using (dc.PushOpacity(0.25))
            dc.DrawEllipse(null, new Pen(Foreground, StrokeThickness), center, r, r);

        double startRad = (_angle - 90) * Math.PI / 180;
        double endRad = startRad + 240 * Math.PI / 180; // 240° sweep leaves the classic open gap
        var p1 = new Point(center.X + r * Math.Cos(startRad), center.Y + r * Math.Sin(startRad));
        var p2 = new Point(center.X + r * Math.Cos(endRad), center.Y + r * Math.Sin(endRad));

        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(p1, false);
            g.ArcTo(p2, new Size(r, r), 0, false, SweepDirection.Clockwise);
            g.EndFigure(false);
        }
        dc.DrawGeometry(null, new Pen(Foreground, StrokeThickness), arc);
    }
}