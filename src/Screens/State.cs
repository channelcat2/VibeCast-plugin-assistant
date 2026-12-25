using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace VibeCast.Assist.Screens;

/// <summary>On a cover: whether it will be downloaded, and then how far it is. The line only grows by a transform.</summary>
internal sealed class State : Grid
{
    private const double Round = 12;
    private readonly Rectangle _shade = new() { RadiusX = Round, RadiusY = Round, Fill = new SolidColorBrush(Color.FromArgb(0xC4, 8, 9, 12)), Opacity = 0 };
    private readonly Border _low = new() { VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new(0, 0, Round, Round), Padding = new(10, 34, 10, 12), Opacity = 0,
        Background = new LinearGradientBrush(Color.FromArgb(0, 8, 9, 12), Color.FromArgb(0xF2, 8, 9, 12), new Point(0, 0), new Point(0, 0.42)) };
    private readonly TextBlock _text = Ui.Label("", 17, Ui.Text, bold: true);
    private readonly Border _line = new() { Height = 6, CornerRadius = new(3), Background = new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)), Margin = new(0, 8, 0, 0), ClipToBounds = true };
    private readonly ScaleTransform _far = new(0, 1);
    private readonly Border _mark = new() { Width = 34, Height = 34, CornerRadius = new(17), BorderThickness = new(2), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new(8), Opacity = 0 };
    private readonly Path _tick = new() { Data = Geometry.Parse("M4,11 L9,16 L18,5"), Stroke = Brushes.Black, StrokeThickness = 3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    public State(double wide)
    {
        IsHitTestVisible = false;
        (_text.MaxWidth, _text.TextAlignment, _text.HorizontalAlignment) = (wide - 16, TextAlignment.Center, HorizontalAlignment.Center);
        _line.Child = new Border { Background = Ui.Accent, CornerRadius = new(3), RenderTransform = _far };
        _low.Child = Ui.Stack(_text, _line);
        _mark.Child = _tick;
        foreach (var e in new UIElement[] { _shade, _low, _mark }) Children.Add(e);
    }

    public void Show(Batch b, Batch.Entry e)
    {
        void To(UIElement what, double much) => Ui.Animate(what, OpacityProperty, much, 220);
        To(_shade, e.Taken ? 0 : 0.85);
        To(_mark, b.Started && e.Now is not { Done: true } ? 0 : 1);
        var on = e.Taken && (!b.Started || e.Now is { Done: true });
        (_mark.Background, _mark.BorderBrush, _tick.Visibility) = (on ? Ui.Accent : new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), on ? Ui.Accent : Ui.Text, on ? Visibility.Visible : Visibility.Hidden);
        To(_low, b.Started && e.Taken ? 1 : 0);
        _text.Text = e.Wrong is not null ? "Not started" : e.Now is { Part: { } p, Done: false } ? e.Now.Text.Replace("Downloading ", "") : e.Now?.Text ?? "Asked for";
        _text.Foreground = e.Wrong is not null ? Ui.Danger : Ui.Text;
        var part = e.Wrong is null ? e.Now?.Part : null;
        _line.Visibility = part is null || e.Now is { Done: true } ? Visibility.Collapsed : Visibility.Visible;
        Ui.Animate(_far, ScaleTransform.ScaleXProperty, part ?? 0, 900);
    }
}
