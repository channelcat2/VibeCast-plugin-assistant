using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace VibeCast.Assist.Screens;

/// <summary>
/// The conversation, over whatever is on. What was asked and answered goes up as it grows, and the last of it stays in sight above the assistant
/// and its buttons at the bottom.
/// </summary>
internal sealed class TalkScreen : Screen
{
    private const double Side = 70, Bar = 978, First = 80;
    private readonly AssistantPlugin _plugin;
    private readonly IPluginHost _host;
    private readonly double _wide;
    private readonly StackPanel _column = new();
    private readonly TranslateTransform _lift = new(0, Bar), _dark = new(0, 420);
    private readonly Orb _orb;
    private readonly TextBlock _doing = Ui.Label("", 25, Ui.Dim);
    private readonly ChipRow _chips = new() { HoverFocus = true, Active = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _plan = Ui.Label("", 18, Ui.Dim);
    private readonly List<CardRow> _rows = [];
    private readonly CancellationTokenSource _gone = new();
    private readonly DispatcherTimer _wait = new() { Interval = TimeSpan.FromMilliseconds(260) };
    private StackPanel? _turn;
    private Words? _words;
    private IReadOnlyList<string> _replies = [];
    private readonly List<Shelf> _shelves = [];
    private string? _refused;
    private Trouble? _trouble;
    private bool _busy, _moved;
    public bool Thinks => _busy;
    /// <summary>Nothing was asked here before the last question.</summary>
    public bool Alone => _column.Children.Count < 2;
    private int _at = -1; // The row in focus, or -1 for the buttons.
    private double _settled;

    public TalkScreen(AssistantPlugin plugin, IPluginHost host, bool over)
    {
        (_plugin, _host, _wide) = (plugin, host, host.ViewSize.Width / host.UiScale);
        ClipToBounds = true;
        // Over VibeCast's own pages all of it gets dark. Over a film only what is behind the words does, and it stays in sight.
        if (!over) Children.Add(new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(0xEE, 0x08, 0x09, 0x0C)) });
        // In a canvas, for a grid would cut off what is taller than the page.
        Children.Add(new Canvas { Children = { new Rectangle
        {
            RenderTransform = _dark, Height = 1500, Width = _wide,
            Fill = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1), GradientStops = { new(Color.FromArgb(0, 8, 9, 12), 0), new(Color.FromArgb(0xD2, 8, 9, 12), 0.17), new(Color.FromArgb(0xF0, 8, 9, 12), 0.36), new(Color.FromArgb(0xF6, 8, 9, 12), 1) } },
        } } });
        (_column.RenderTransform, _column.Width) = (_lift, _wide - 2 * Side);
        var view = new Canvas { ClipToBounds = true, Height = Bar, VerticalAlignment = VerticalAlignment.Top, Children = { _column } };
        Canvas.SetLeft(_column, Side);
        Children.Add(view);
        _orb = new Orb(60, over ? 30 : null) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new(Side, 994, 0, 0) };
        Children.Add(_orb);
        _doing.TextWrapping = TextWrapping.NoWrap;
        _doing.MaxWidth = 900;
        _doing.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Height = 66, VerticalAlignment = VerticalAlignment.Top, Margin = new(Side + 88, 991, 0, 0), Children = { _chips, _doing } });
        (_plan.HorizontalAlignment, _plan.VerticalAlignment, _plan.Margin) = (HorizontalAlignment.Right, VerticalAlignment.Top, new(0, 1012, Side, 0));
        Children.Add(_plan);
        // What it does is only said when it takes a while, or the line would flicker.
        _wait.Tick += (_, _) => { _wait.Stop(); Say(_next); };
        _follow.Tick += (_, _) => Look();
        _column.SizeChanged += (_, _) => Settle();
        Loaded += (_, _) => Settle();
    }

    public override void OnShown() => Settle();
    public override void SetActive(bool active) { }
    public override void Close() { _gone.Cancel(); _wait.Stop(); _follow.Stop(); }

    // ---- What comes ----

    public void Ask(string words)
    {
        _words?.End();
        (_busy, _moved, _refused, _trouble, _replies) = (true, false, null, null, []);
        _shelves.Clear();
        HasFound = false;
        _turn = new StackPanel { Margin = new(0, _column.Children.Count > 0 ? 44 : 0, 0, 0) };
        var asked = Ui.Label($"“{words}”", 25, Ui.Dim, maxWidth: 1300);
        asked.MaxHeight = 70;
        _turn.Children.Add(asked);
        Ui.Animate(asked, OpacityProperty, 1, 260, 0);
        _words = new Words(37, 1360) { Margin = new(0, 14, 0, 0) };
        _words.Written += Written;
        _turn.Children.Add(_words);
        _column.Children.Add(_turn);
        Focus(-1);
        _orb.Mood = Mood.Thinks;
        Doing(null);
        Chips();
        _plan.Text = _plugin.UsesPlan ? "Using ChatGPT plan" : _plugin.Who;
    }

    public void Say(string? doing)
    {
        _doing.Text = doing is null ? "Thinking…" : doing + "…";
        Ui.Animate(_doing, OpacityProperty, _busy ? 1 : 0, 220, 0);
    }
    private string? _next;
    public void Doing(string? what) { _next = what; if (!_wait.IsEnabled) _wait.Start(); }

    public void Write(string text)
    {
        if (_words is not { } w) return;
        w.Add(text);
        // The words say enough by themselves.
        _wait.Stop();
        if (_doing.Text.Length > 0) { _doing.Text = ""; Ui.Animate(_doing, OpacityProperty, 0, 160); }
    }

    public void Show(Shelf shelf)
    {
        // The cards come once the words are there, so that one reads first and then looks.
        _shelves.Add(shelf);
        if (_words is { } w) w.End();
    }

    /// <summary>What VibeCast found by itself is there at once. The answer comes in above it.</summary>
    public void Found(Shelf shelf) { _shelves.Add(shelf); Written(); HasFound = true; }
    /// <summary>The last question has such a row.</summary>
    public bool HasFound { get; private set; }

    public void Offer(IReadOnlyList<string> replies) { _replies = replies; if (!_busy) Chips(); }
    public void Refuse(string what) => _refused = what;

    private void Written()
    {
        foreach (var s in _shelves)
        {
            var row = new CardRow(s, _wide - 2 * Side, _host.UiScale, _gone.Token) { Margin = new(0, 30, 0, 0) };
            var at = _rows.Count;
            row.Hovered += () => Focus(at);
            row.Clicked += () => Pick(row);
            _rows.Add(row);
            _turn!.Children.Add(row);
            if (s.Batch is { } b) { if (b.Started) Follow(); }
            // For downloads the button to start them is what comes next.
            if (!_moved && _at < 0 && s.Batch is not { Started: false }) { Focus(at); _moved = true; }
        }
        _shelves.Clear();
        if (Offered is not null && !_busy) { Chips(); if (_at < 0) _chips.Focus(0); }
    }

    // ---- Downloads ----

    /// <summary>What waits for a yes: only in the last answer.</summary>
    public CardRow? Offered => _rows.LastOrDefault(r => r.Parent == _turn && r.Batch is { Started: false });
    private readonly DispatcherTimer _follow = new() { Interval = TimeSpan.FromSeconds(4) };
    private bool _asks;

    private void Pick(CardRow row)
    {
        if (row.Batch is not { Started: false }) { _plugin.Choose(row.Pick, row.Starts, row.Place); return; }
        row.Turn();
        Chips();
    }

    /// <summary>The person said yes to it, by button or by voice.</summary>
    public async void StartOffered()
    {
        if (Offered is not { Batch: { Count: > 0 } b } row || Environment.TickCount64 - b.Since < 600) return;
        b.Started = true;
        Instead(b.Count == 1 ? "All right, this one is being asked for." : $"All right, these {b.Count} are being asked for.");
        row.Refresh();
        Chips();
        await _plugin.StartAll(b, row.Refresh);
        var wrong = b.Count - b.On;
        Instead(b.On == 0 ? "That didn't work. Choose one of them to see why." : (b.On == 1 ? "It has started." : $"{b.On} have started.") + (wrong > 0 ? $" {wrong} couldn't be: choose {(wrong == 1 ? "it" : "one")} to see why." : "") + (b.Replaces is { Length: > 0 } gone ? " " + gone : "") + " You can close this, and ask me how your downloads are at any time.");
        if (!_gone.IsCancellationRequested) Follow();
    }

    /// <summary>Other words in the place of the answer, which is over with what they did.</summary>
    internal void Instead(string text)
    {
        if (_turn is null || _words is not { } old || _turn.Children.IndexOf(old) is not (>= 0 and var at)) return;
        _turn.Children.RemoveAt(at);
        _words = new Words(37, 1360) { Margin = old.Margin };
        _turn.Children.Insert(at, _words);
        _words.Add(text);
        _words.End();
    }

    /// <summary>Asks every few seconds how far they are, for as long as the page is open.</summary>
    private void Follow() { if (!_follow.IsEnabled) { _follow.Start(); Look(); } }
    private async void Look()
    {
        var rows = _rows.Where(r => r.Batch is { Goes: true }).ToList();
        if (rows.Count == 0) { _follow.Stop(); return; }
        if (_asks) return;
        _asks = true;
        if (await _plugin.Downloads(_gone.Token) is { } now && !_gone.IsCancellationRequested) foreach (var r in rows) { r.Batch!.Take(now); r.Refresh(); }
        _asks = false;
    }

    public void Ended(Trouble? trouble)
    {
        (_busy, _trouble) = (false, trouble);
        _wait.Stop();
        Ui.Animate(_doing, OpacityProperty, 0, 160);
        _orb.Mood = _plugin.Talking ? Mood.Talks : Mood.Rests;
        if (trouble is not null)
        {
            var t = Ui.Label(trouble.Message, 28, Ui.Danger, maxWidth: 1300).Margin(0, 14, 0, 0);
            _turn!.Children.Add(t);
            Ui.Animate(t, OpacityProperty, 1, 260, 0);
        }
        _words?.End();
        Chips();
        // They asked about what is on, which can't be answered without it. So it is offered at once, and takes one press.
        if (_refused is "screen" or "pictures" && trouble is null && !_offered) { _offered = true; _plugin.Allow(_refused); }
    }
    private bool _offered;

    public void Talks(bool on) { if (!_busy || on) _orb.Mood = on ? Mood.Talks : Mood.Rests; if (!_busy) Chips(); }

    // ---- The buttons ----

    private void Chips()
    {
        var at = _chips.Index;
        var was = at < _chips.Children.Count ? ((Chip)_chips.Children[at]).Label : null;
        _chips.Clear();
        void Add(string label, Action act) => _chips.Add(label, act, 22);
        if (_busy) Add("Stop", _plugin.StopAnswer);
        else
        {
            if (Offered?.Batch is { Count: > 0 } b) { if (b.Since == 0) b.Since = Environment.TickCount64; Add(b.Button, StartOffered); }
            if (_trouble is { Settings: true }) Add("Open the settings", _plugin.ShowSettings);
            if (_trouble is not null) Add("Try again", _plugin.Again);
            if (_trouble is not null && _plugin.CanSearch) Add("Search instead", _plugin.SearchInstead);
            if (_plugin.LimitReached(_trouble)) Add("Manage usage", () => ChatGptPlan.Browse(ChatGptPlan.Usage));
            if (_refused is { } what) Add(what == "history" ? "Let it see what I watched" : what == "pictures" ? "Let it see the picture" : "Let it see what's on", () => _plugin.Allow(what));
            foreach (var r in _replies) Add(r, () => _plugin.Ask(r));
            if (_plugin.Talking) Add("Be quiet", _plugin.Hush);
            Add("Write", _plugin.Write);
            if (_column.Children.Count > 1) Add("Start over", _plugin.Fresh);
            Add("Close", () => _host.ShowOver(null));
        }
        _doing.Margin = new(_busy ? 22 : 0, 0, 0, 0);
        for (var i = 0; i < _chips.Children.Count; i++) if (((Chip)_chips.Children[i]).Label == was) { _chips.Focus(i); break; }
    }

    // ---- Moving about ----

    private void Focus(int row)
    {
        if (_at >= 0 && _at < _rows.Count) _rows[_at].Active = false;
        _at = row;
        if (row >= 0) _rows[row].Active = true;
        _chips.Active = row < 0;
        Settle();
    }

    /// <summary>Brings what is in focus into sight, and otherwise the end of what was said.</summary>
    private void Settle()
    {
        if (_column.ActualHeight <= 0 || !IsLoaded) return;
        double Y(UIElement e) => e.TranslatePoint(new(0, 0), _column).Y;
        var y = Bar - 14 - _column.ActualHeight;
        if (_at >= 0)
        {
            // The answer above the first row stays, as long as both fit.
            var row = _rows[_at];
            var turn = (FrameworkElement)row.Parent;
            var (top, end) = (Y(row), Y(row) + CardRow.Tall);
            var head = row == turn.FindFirst() && end - Y(turn) < Bar - First ? Y(turn) : top;
            y = Math.Max(y, First - head);
            y = Math.Min(y, Bar - 14 - end);
        }
        if (Math.Abs(y - _settled) > 0.5)
        {
            Ui.Animate(_lift, TranslateTransform.YProperty, y, 420);
            _settled = y;
        }
        Ui.Animate(_dark, TranslateTransform.YProperty, Math.Clamp(y - 200, -260, 560), 420);
        // What would be cut off at the top steps back.
        foreach (StackPanel turn in _column.Children)
            foreach (FrameworkElement e in turn.Children)
            {
                var from = Y(e) + y;
                var seen = from >= -6 || from + e.ActualHeight > 300 && e is Words ? 1 : 0.0;
                if ((double?)e.Tag == seen || e.ActualHeight <= 0) continue;
                if (e.Tag is not null || seen == 0) Ui.Animate(e, OpacityProperty, seen, 260);
                e.Tag = seen;
            }
    }

    public override bool OnNav(Nav key)
    {
        _plugin.Used();
        switch (key)
        {
            case Nav.Up or Nav.Down:
                _moved = true;
                // From the buttons up to the last row, and down past it back to them.
                var to = key == Nav.Up ? _at < 0 ? _rows.Count - 1 : _at - 1 : _at < 0 ? -2 : _at + 1 >= _rows.Count ? -1 : _at + 1;
                if (_rows.Count == 0 || to < -1 || key == Nav.Up && to < 0) return true;
                Focus(to);
                Sounds.Play(Cue.Move);
                return true;
            case Nav.Left or Nav.Right:
                _moved = true;
                if (_at < 0) _chips.OnNav(key);
                else if (_rows[_at].Step(key == Nav.Left ? -1 : 1)) Sounds.Play(Cue.Move);
                return true;
            case Nav.Select when _at < 0: return _chips.OnNav(key);
            case Nav.Select: Sounds.Play(Cue.Select); Pick(_rows[_at]); return true;
            case Nav.PlayPause or Nav.Play when _at >= 0 && !_plugin.Talking: _ = _plugin.Does(_rows[_at].Pick, "play"); return true;
            case Nav.Menu when _at >= 0: _plugin.Menu(_rows[_at].Pick); return true;
            case Nav.Stop or Nav.Pause or Nav.PlayPause: if (_busy) _plugin.StopAnswer(); else _plugin.Hush(); return true;
            case Nav.Back: Sounds.Play(Cue.Back); return false;
            default: return true;
        }
    }
}

internal static class Rows
{
    public static CardRow? FindFirst(this FrameworkElement turn) => ((Panel)turn).Children.OfType<CardRow>().FirstOrDefault();
}
