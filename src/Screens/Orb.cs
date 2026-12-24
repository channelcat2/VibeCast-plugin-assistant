using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace VibeCast.Assist.Screens;

internal enum Mood { Rests, Thinks, Talks }

/// <summary>
/// The assistant itself: a small ball of light. Everything in it only turns, grows or fades, which the graphics card does alone, and its movements
/// change their speed rather than starting again, so it never jumps.
/// </summary>
internal sealed class Orb : Grid
{
    private readonly List<AnimationClock> _clocks = [];
    private readonly ScaleTransform _size = new(1, 1);
    private readonly Ellipse _glow;
    private Mood _mood;

    /// <param name="rate">Pictures a second. Fewer over a film, where Windows has to put them together. Null for all.</param>
    public Orb(double size, int? rate = null)
    {
        (Width, Height, IsHitTestVisible) = (size, size, false);
        _glow = new Ellipse { Margin = new(-size * 0.45), Opacity = 0.35, Fill = Soft(Color.FromRgb(0xE5, 0xA0, 0x0D), 0.6) };
        Children.Add(_glow);
        var ball = new Grid { Clip = new EllipseGeometry(new(size / 2, size / 2), size / 2, size / 2), Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x14, 0x3A)) };
        void Light(Color colour, double wide, double off, double seconds, bool back)
        {
            var turn = new RotateTransform(0, size / 2, size / 2);
            var e = new Ellipse { Width = size * wide, Height = size * wide, Fill = Soft(colour, 1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new(size * off, size * (off - 0.12), 0, 0) };
            ball.Children.Add(new Grid { Children = { e }, RenderTransform = turn });
            Run(turn, RotateTransform.AngleProperty, new DoubleAnimation(0, back ? -360 : 360, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever }, rate);
        }
        Light(Color.FromRgb(0xF2, 0x5C, 0x54), 1.05, -0.25, 11, false);
        Light(Color.FromRgb(0x6C, 0x5C, 0xE7), 0.95, 0.25, 15, true);
        Light(Color.FromRgb(0xF7, 0xB7, 0x31), 0.85, -0.05, 7, true);
        Light(Color.FromRgb(0x4E, 0xC5, 0xE8), 0.6, 0.35, 9, false);
        ball.Children.Add(new Ellipse { Fill = new RadialGradientBrush(Color.FromArgb(0x90, 255, 255, 255), Colors.Transparent) { GradientOrigin = new(0.35, 0.2), Center = new(0.38, 0.25), RadiusX = 0.4, RadiusY = 0.32 } });
        Children.Add(ball);
        RenderTransformOrigin = new(0.5, 0.5);
        RenderTransform = _size;
        var beat = new DoubleAnimation(0.97, 1.05, TimeSpan.FromSeconds(2.4)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Run(_size, ScaleTransform.ScaleXProperty, beat, rate);
        Run(_size, ScaleTransform.ScaleYProperty, beat, rate);
        // It moves only while it can be seen. One that was made and never shown would otherwise keep the whole app drawing for ever.
        IsVisibleChanged += (_, _) => { foreach (var c in _clocks) if (IsVisible) c.Controller?.Resume(); else c.Controller?.Pause(); };
    }

    public Mood Mood
    {
        get => _mood;
        set
        {
            if (_mood == value) return;
            _mood = value;
            foreach (var c in _clocks) if (c.Controller is { } k) k.SpeedRatio = value switch { Mood.Thinks => 3.2, Mood.Talks => 1.9, _ => 1 };
            Ui.Animate(_glow, OpacityProperty, value switch { Mood.Thinks => 0.75, Mood.Talks => 0.95, _ => 0.35 }, 500);
        }
    }

    private void Run(Animatable on, DependencyProperty what, DoubleAnimation how, int? rate)
    {
        if (rate is not null) Timeline.SetDesiredFrameRate(how, rate);
        var clock = how.CreateClock();
        on.ApplyAnimationClock(what, clock);
        clock.Controller?.Pause();
        _clocks.Add(clock);
    }

    private static RadialGradientBrush Soft(Color c, double most)
    {
        var b = new RadialGradientBrush { GradientStops = { new(Color.FromArgb((byte)(255 * most), c.R, c.G, c.B), 0), new(Color.FromArgb((byte)(150 * most), c.R, c.G, c.B), 0.45), new(Color.FromArgb(0, c.R, c.G, c.B), 1) } };
        b.Freeze();
        return b;
    }
}
