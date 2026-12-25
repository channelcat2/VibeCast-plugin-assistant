using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace VibeCast.Assist.Screens;

/// <summary>A row of suggestions with their artwork. The places are worked out once, and all that moves is a transform.</summary>
internal sealed class CardRow : Canvas
{
    private const double Grown = 1.04, High = 236, Gap = 24, Top = 44, Round = 12, Line = Top + High + 14;
    public const double Tall = Line + 62 + 44;
    private readonly TextBlock _title;
    private readonly List<State> _states = [];
    public Batch? Batch => _shelf.Batch;
    private readonly Shelf _shelf;
    private readonly double _wide;
    private readonly Canvas _track = new();
    private readonly TranslateTransform _slide = new();
    private readonly List<(double X, double W, FrameworkElement Card, ScaleTransform Size)> _cards = [];
    private readonly Border _light = new() { BorderBrush = Ui.Accent, BorderThickness = new(4), CornerRadius = new(Round + 6), Opacity = 0, IsHitTestVisible = false, Height = High * Grown + 12 };
    private readonly TranslateTransform _lightAt = new();
    private readonly TextBlock _why;
    private readonly CancellationTokenSource _gone;
    private bool _active, _lit;
    private double _from;

    public int Index { get; private set; }
    public Pick Pick => _shelf.Picks[Index].Pick;
    public bool Starts => _shelf.Starts;
    public Place? Place => _shelf.Places?.GetValueOrDefault(Pick.Id);
    public event Action? Hovered, Clicked;

    public CardRow(Shelf shelf, double wide, double scale, CancellationToken gone)
    {
        (_shelf, _wide, Width, Height) = (shelf, wide, wide, Tall);
        _gone = CancellationTokenSource.CreateLinkedTokenSource(gone);
        Children.Add(_title = Ui.Label(shelf.Title, 24, bold: true, maxWidth: wide));
        _title.TextWrapping = TextWrapping.NoWrap;
        _track.RenderTransform = _slide;
        SetTop(_track, Top);
        Children.Add(_track);
        _light.RenderTransform = _lightAt;
        SetTop(_light, -High * (Grown - 1) / 2 - 6);
        var x = 0.0;
        for (var i = 0; i < shelf.Picks.Count; i++)
        {
            var p = shelf.Picks[i].Pick;
            var w = p.Wide ? High * 16 / 9 : p.Kind == PickKind.Game ? High * 0.86 : High * 2 / 3;
            var size = new ScaleTransform(1, 1, w / 2, High / 2);
            var card = Card(p, w, scale, i);
            if (shelf.Batch is not null) { var s = new State(w); _states.Add(s); card.Children.Add(s); }
            card.RenderTransform = size;
            SetLeft(card, x);
            _track.Children.Add(card);
            var (name, sub) = (Ui.Label(p.Title, 20, maxWidth: w), Ui.Label(shelf.Batch is null ? Under(p) : string.Join("  ·  ", new[] { p.Quality, Batch.Size(p.Bytes), p.Quality.Length == 0 ? p.Year?.ToString() : null }.Where(s => !string.IsNullOrEmpty(s))), 17, Ui.Dim, maxWidth: w));
            foreach (var t in new[] { name, sub }) (t.TextWrapping, t.Width) = (TextWrapping.NoWrap, w);
            SetLeft(name, x); SetTop(name, High + 12);
            SetLeft(sub, x); SetTop(sub, High + 38);
            _track.Children.Add(name);
            _track.Children.Add(sub);
            _cards.Add((x, w, card, size));
            // One after the other they come up from below.
            var (at, rise) = (Math.Min(i, 12), new TranslateTransform(0, 46));
            foreach (var e in new FrameworkElement[] { card, name, sub })
            {
                e.Opacity = 0;
                Ui.Move(e, OpacityProperty, 1, 380, 60 + at * 55, 0);
                if (e != card) e.RenderTransform = rise; else card.RenderTransform = new TransformGroup { Children = { size, rise } };
            }
            Ui.Move(rise, TranslateTransform.YProperty, 0, 520, 60 + at * 55, 46);
            x += w + Gap;
        }
        _track.Children.Add(_light);
        _why = Ui.Label("", 23, Ui.Text, maxWidth: wide);
        (_why.TextWrapping, _why.Opacity) = (TextWrapping.NoWrap, 0);
        SetTop(_why, Line + 60);
        Children.Add(_why);
        Refresh();
        Unloaded += (_, _) => _gone.Cancel();
    }

    /// <summary>Shows where the downloads stand now.</summary>
    public void Refresh()
    {
        if (Batch is not { } b) return;
        _title.Inlines.Clear();
        _title.Inlines.Add(b.Started && b.All.All(e => e.Label.Length == 0) ? _shelf.Title : b.Title);
        if (!b.Started && string.Join("  ·  ", new[] { b.Rest, b.Note }.Where(s => s.Length > 0)) is { Length: > 0 } more) _title.Inlines.Add(new System.Windows.Documents.Run("     " + more) { Foreground = Ui.Dim, FontSize = 19, FontWeight = FontWeights.Normal });
        for (var i = 0; i < _states.Count; i++) _states[i].Show(b, b.All[i]);
        Explain();
    }

    /// <summary>In or out of what will be started.</summary>
    public void Turn() { if (Batch is not { Started: false } b) return; b.All[Index].Taken ^= true; Refresh(); }

    private string Why()
    {
        if (Batch is not { } b) return _shelf.Picks[Index].Why;
        var e = b.All[Index];
        if (!b.Started) return $"{e.Label}.{(e.Pick.Quality.Length > 0 ? $"  Now {string.Join(", ", new[] { e.Pick.Quality, Batch.Size(e.Pick.Bytes) }.Where(s => s.Length > 0))}." : "")}  OK {(e.Taken ? "leaves it out" : "takes it in again")}.";
        return e.Wrong ?? (e.Now is { } n ? n.Text + (n.Detail.Length > 0 ? "  ·  " + n.Detail : "") : e.Taken ? "Asked for" : "Left out");
    }

    private void Explain()
    {
        _why.Inlines.Clear();
        var (why, where) = (Why(), Batch is null ? Pick.Where : "");
        _why.Inlines.Add(why);
        if (where.Length > 0) _why.Inlines.Add(new System.Windows.Documents.Run((why.Length > 0 ? "   " : "") + where) { Foreground = Ui.Accent });
    }

    private static string Under(Pick p) => string.Join("  ·  ", new[]
    {
        p.Detail, p.Year?.ToString(), p.Minutes > 0 ? p.Minutes < 60 ? $"{p.Minutes} min" : p.Minutes % 60 == 0 ? $"{p.Minutes / 60} h" : $"{p.Minutes / 60} h {p.Minutes % 60:00}" : null, p.Rating is { } r ? $"★ {r:0.0}" : null,
    }.Where(s => !string.IsNullOrEmpty(s)));

    private Grid Card(Pick p, double w, double scale, int index)
    {
        var card = new Grid { Width = w, Height = High, Cursor = Cursors.Hand };
        var hue = Math.Abs(Wording.Bare(p.Title).Aggregate(17, (h, c) => h * 31 + c)) % 360;
        var ground = new Rectangle { RadiusX = Round, RadiusY = Round, Fill = new LinearGradientBrush(Shade(hue, 0.30), Shade(hue + 40, 0.13), 60) };
        card.Children.Add(ground);
        // Until there is a picture, and when there is none, its name is on it.
        var name = Ui.Label(p.Title, 23, bold: true, maxWidth: w - 32);
        (name.HorizontalAlignment, name.VerticalAlignment, name.TextAlignment, name.Opacity) = (HorizontalAlignment.Center, VerticalAlignment.Center, TextAlignment.Center, 0.85);
        name.MaxHeight = High - 40;
        card.Children.Add(name);
        if (p.Picture is not null)
        {
            var shine = new Rectangle { RadiusX = Round, RadiusY = Round, Fill = Brushes.White, Opacity = 0.04 };
            shine.BeginAnimation(OpacityProperty, new DoubleAnimation(0.03, 0.13, TimeSpan.FromMilliseconds(800)) { AutoReverse = true, BeginTime = TimeSpan.FromMilliseconds(index * 90), RepeatBehavior = RepeatBehavior.Forever });
            card.Children.Add(shine);
            Load(p, card, shine, name, w, (int)Math.Ceiling(w * scale));
        }
        card.MouseEnter += (_, _) => { if (Pointer.Hidden || (_active && Index == index)) return; Index = index; Hovered?.Invoke(); Paint(true); };
        card.MouseLeftButtonUp += (_, e) => { e.Handled = true; Index = index; Hovered?.Invoke(); Paint(true); Clicked?.Invoke(); };
        return card;
    }

    private async void Load(Pick p, Grid card, Rectangle shine, TextBlock name, double w, int pixels)
    {
        BitmapSource? picture = null;
        try { picture = await p.Picture!(pixels, _gone.Token); }
        catch (Exception e) when (e is OperationCanceledException or System.Net.Http.HttpRequestException or System.IO.IOException or NotSupportedException or System.IO.FileFormatException or InvalidOperationException) { }
        shine.BeginAnimation(OpacityProperty, null);
        shine.Opacity = 0;
        if (picture is null || _gone.IsCancellationRequested) return;
        var whole = p.Kind == PickKind.Game && !p.Wide;
        var brush = new ImageBrush(picture) { Stretch = whole ? Stretch.Uniform : Stretch.UniformToFill, AlignmentY = whole ? AlignmentY.Bottom : AlignmentY.Center };
        if (brush.CanFreeze) brush.Freeze();
        RenderOptions.SetBitmapScalingMode(card, BitmapScalingMode.HighQuality);
        var r = new Rectangle { RadiusX = Round, RadiusY = Round, Fill = brush, Opacity = 0 };
        card.Children.Insert(card.Children.OfType<State>().FirstOrDefault() is { } state ? card.Children.IndexOf(state) : card.Children.Count, r);
        Ui.Animate(r, OpacityProperty, 1, 340);
        Ui.Animate(name, OpacityProperty, 0, 200);
        if (whole) Ui.Animate(card.Children[0], OpacityProperty, 0, 340); // A box of another shape stands by itself.
    }

    private static Color Shade(double hue, double light)
    {
        double F(double n) { var k = (n + hue / 30) % 12; return light - 0.45 * light * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)); }
        return Color.FromRgb((byte)(255 * F(0)), (byte)(255 * F(8)), (byte)(255 * F(4)));
    }

    public bool Active { get => _active; set { if (_active == value) return; _active = value; Paint(false); } }

    public bool Step(int by)
    {
        if (Index + by < 0 || Index + by >= _cards.Count) return false;
        Index += by;
        Paint(true);
        return true;
    }

    private void Paint(bool glides)
    {
        for (var i = 0; i < _cards.Count; i++)
            foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) Ui.Animate(_cards[i].Size, p, _active && i == Index ? Grown : 1, 180);
        Ui.Animate(_light, OpacityProperty, _active ? 1 : 0, 160);
        var (x, w, _, _) = _cards[Index];
        // The one in focus with a part of its neighbours, so that one sees that there are more.
        var end = Math.Max(0, _cards[^1].X + _cards[^1].W - _wide);
        _from = Math.Clamp(Math.Min(Math.Max(_from, x + w + 90 - _wide), Math.Max(0, x - 90)), 0, end);
        Ui.Animate(_slide, TranslateTransform.XProperty, -_from, 260);
        var (left, wide) = (x - w * (Grown - 1) / 2 - 6, w * Grown + 12);
        if (glides && _lit) { Ui.Animate(_lightAt, TranslateTransform.XProperty, left, 180); Ui.Animate(_light, WidthProperty, wide, 180, _light.ActualWidth); }
        else { _lightAt.BeginAnimation(TranslateTransform.XProperty, null); _light.BeginAnimation(WidthProperty, null); (_lightAt.X, _light.Width) = (left, wide); }
        _lit = _active;
        Explain();
        Ui.Animate(_why, OpacityProperty, _active ? 1 : 0, 220, _active ? 0.2 : null);
    }
}
