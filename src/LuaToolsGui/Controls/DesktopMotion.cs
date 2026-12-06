using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace LuaToolsGui.Controls;

/// <summary>Short entrance effects only: no changes to layout, hit testing, command timing or view lifetime.</summary>
public sealed class DesktopMotion : AvaloniaObject
{
    public static readonly AttachedProperty<bool> RevealProperty =
        AvaloniaProperty.RegisterAttached<DesktopMotion, Control, bool>("Reveal");

    private static readonly ConditionalWeakTable<Control, Entrance> Active = new();
    public static bool Enabled => Environment.GetEnvironmentVariable("LUATOOLS_REDUCE_MOTION") != "1";

    static DesktopMotion()
    {
        RevealProperty.Changed.AddClassHandler<Control>((control, _) =>
        {
            control.AttachedToVisualTree -= OnAttached;
            control.DetachedFromVisualTree -= OnDetached;
            if (GetReveal(control))
            {
                control.AttachedToVisualTree += OnAttached;
                control.DetachedFromVisualTree += OnDetached;
            }
            else Stop(control);
        });
        Visual.IsVisibleProperty.Changed.AddClassHandler<Control>((control, _) =>
        {
            if (!GetReveal(control)) return;
            if (!control.IsVisible) Stop(control);
            else if (TopLevel.GetTopLevel(control) is not null) Play(control, 170, 0);
        });
    }

    public static bool GetReveal(Control control) => control.GetValue(RevealProperty);
    public static void SetReveal(Control control, bool value) => control.SetValue(RevealProperty, value);

    private static void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Control { IsVisible: true } control) Play(control, 170, 0);
    }

    private static void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Control control) Stop(control);
    }

    public static void Play(Control control, int milliseconds = 190, double lift = 6)
    {
        Stop(control);
        if (!Enabled || !control.IsVisible || TopLevel.GetTopLevel(control) is null) return;
        // Only explicitly marked surfaces are animated. Preserve their original values.
        var entry = new Entrance(control, milliseconds, lift);
        Active.Add(control, entry);
        entry.Start();
    }

    public static void Stop(Control control)
    {
        if (!Active.TryGetValue(control, out var entry)) return;
        Active.Remove(control);
        entry.Dispose();
    }

    private sealed class Entrance(Control control, int milliseconds, double lift) : IDisposable
    {
        private readonly double _opacity = control.Opacity;
        private readonly ITransform? _transform = control.RenderTransform;
        private readonly TranslateTransform _translation = new();
        private readonly Stopwatch _clock = new();
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };

        public void Start()
        {
            if (lift != 0 && _transform is null)
            {
                _translation.Y = lift;
                control.SetCurrentValue(Visual.RenderTransformProperty, _translation);
            }
            control.SetCurrentValue(Visual.OpacityProperty, _opacity * 0.82);
            _timer.Tick += Tick;
            control.DetachedFromVisualTree += Detached;
            _clock.Start();
            _timer.Start();
        }

        private void Detached(object? sender, VisualTreeAttachmentEventArgs e) => Stop(control);
        private void Tick(object? sender, EventArgs e)
        {
            if (!control.IsVisible || TopLevel.GetTopLevel(control) is null)
            {
                Stop(control);
                return;
            }
            var t = Math.Clamp(_clock.Elapsed.TotalMilliseconds / milliseconds, 0, 1);
            var ease = 1 - Math.Pow(1 - t, 3);
            control.SetCurrentValue(Visual.OpacityProperty, _opacity * (0.82 + 0.18 * ease));
            _translation.Y = lift * (1 - ease);
            if (t >= 1) Stop(control);
        }

        public void Dispose()
        {
            _timer.Stop();
            _timer.Tick -= Tick;
            control.DetachedFromVisualTree -= Detached;
            control.SetCurrentValue(Visual.OpacityProperty, _opacity);
            if (ReferenceEquals(control.RenderTransform, _translation))
                control.SetCurrentValue(Visual.RenderTransformProperty, _transform);
        }
    }
}
