using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace LuaToolsGui.Controls;

/// <summary>Animate discrete vertical mouse-wheel steps; leave native touchpad, keyboard,
/// horizontal scrolling and nested controls alone. No work is scheduled when idle.</summary>
public sealed class SmoothScrollViewer : ScrollViewer
{
    protected override Type StyleKeyOverride => typeof(ScrollViewer);
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _clock = new();
    private double _start, _target, _last;
    private const double Duration = 165;
    private const double WheelStep = 88;

    public SmoothScrollViewer()
    {
        AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, (_, _) => CancelMotion(), RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, (_, _) => CancelMotion(), RoutingStrategies.Tunnel);
        _timer.Tick += (_, _) => Tick();
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Handled || e.KeyModifiers != KeyModifiers.None ||
            Math.Abs(e.Delta.X) > 0.001 || Math.Abs(e.Delta.Y) < 0.99 ||
            Math.Abs(e.Delta.Y - Math.Round(e.Delta.Y)) > 0.001 ||
            Environment.GetEnvironmentVariable("LUATOOLS_REDUCE_MOTION") == "1")
        {
            CancelMotion();
            return;
        }

        // The outer viewer sees tunnel events first; never steal a nested viewer's wheel.
        for (var node = e.Source as Visual; node is not null && node != this; node = node.GetVisualParent())
            if (node is ScrollViewer or ComboBox or TextBox or NumericUpDown or ScrollBar)
                return;

        var current = Offset.Y;
        var max = Math.Max(0, Extent.Height - Viewport.Height);
        if (max <= 0) return;
        var pending = _timer.IsEnabled && Math.Abs(current - _last) < 0.5 ? _target : current;
        var next = Math.Clamp(pending - e.Delta.Y * WheelStep, 0, max);
        if (Math.Abs(next - current) < 0.5)
        {
            CancelMotion();
            return;
        }
        _start = _last = current;
        _target = next;
        _clock.Restart();
        _timer.Start();
        e.Handled = true;
    }

    private void Tick()
    {
        // A scrollbar drag, keyboard navigation, page reset or another native input wins.
        if (Math.Abs(Offset.Y - _last) > 0.5) { CancelMotion(); return; }
        double t = Math.Clamp(_clock.Elapsed.TotalMilliseconds / Duration, 0, 1);
        double ease = 1 - Math.Pow(1 - t, 3);
        double y = Math.Clamp(_start + (_target - _start) * ease, 0, Math.Max(0, Extent.Height - Viewport.Height));
        SetCurrentValue(OffsetProperty, new Vector(Offset.X, y));
        _last = Offset.Y;
        if (t >= 1) CancelMotion();
    }

    public void CancelMotion()
    {
        _timer.Stop();
        _clock.Reset();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        CancelMotion();
        base.OnDetachedFromVisualTree(e);
    }
}
