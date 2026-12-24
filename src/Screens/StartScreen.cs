using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VibeCast.Assist.Screens;

/// <summary>What the tile on the home page opens: some ideas, for who has nothing to say yet.</summary>
internal sealed class StartScreen : Screen
{
    private readonly AssistantPlugin _plugin;
    private readonly IPluginHost _host;
    private readonly List<ChipRow> _rows = [];
    private int _at;

    public StartScreen(AssistantPlugin plugin, IPluginHost host)
    {
        (_plugin, _host, Background) = (plugin, host, new LinearGradientBrush(Color.FromRgb(0x1A, 0x10, 0x2B), Color.FromRgb(0x0C, 0x0D, 0x12), 90));
        Build();
    }

    private void Build()
    {
        Children.Clear();
        _rows.Clear();
        _at = 0;
        var column = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        column.Children.Add(new Orb(170) { Margin = new(0, 0, 0, 74), HorizontalAlignment = HorizontalAlignment.Center });
        var ready = _plugin.Settings.Ready;
        TextBlock Middle(string text, double size, Brush? c, bool bold) { var t = Ui.Label(text, size, c, bold, 1300); (t.HorizontalAlignment, t.TextAlignment) = (HorizontalAlignment.Center, TextAlignment.Center); return t; }
        column.Children.Add(Middle(ready ? "What are you in the mood for?" : "Choose who answers", 58, null, true));
        column.Children.Add(Middle(ready ? "Hold the microphone button of your remote and say it, from anywhere in VibeCast. Or start with one of these."
            : "The assistant can be Claude, ChatGPT, Gemini or Grok. Each works with an account of your own, and ChatGPT also with the plan you may have.", 25, Ui.Dim, false).Margin(0, 14, 0, 46));
        ChipRow Row() { var r = new ChipRow { HoverFocus = true, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 0, 0, 20) }; _rows.Add(r); column.Children.Add(r); return r; }
        if (ready)
        {
            var ideas = Ideas.For(DateTime.Now);
            for (var i = 0; i < ideas.Count; i += 3) { var row = Row(); foreach (var idea in ideas.Skip(i).Take(3)) row.Add(idea, () => _plugin.Ask(idea), 25); }
        }
        var last = Row();
        if (ready) last.Add("Write", _plugin.Write, 25);
        last.Add("Settings", () => _host.ShowSettings("Assistant"), 25);
        for (var i = 0; i < _rows.Count; i++) { var at = i; _rows[i].MouseEnter += (_, _) => { if (!Pointer.Hidden) Go(at); }; }
        _rows[0].Active = true;
        Children.Add(column);
    }

    public override void OnShown() => Build();

    private void Go(int to)
    {
        if (to < 0 || to >= _rows.Count || to == _at) return;
        // Down to the one that is closest.
        var middle = _rows[_at].Children[_rows[_at].Index] is FrameworkElement on ? on.TranslatePoint(new(on.ActualWidth / 2, 0), this).X : 0;
        _rows[_at].Active = false;
        _at = to;
        var row = _rows[to];
        row.Focus(Enumerable.Range(0, row.Children.Count).MinBy(i => Math.Abs(((FrameworkElement)row.Children[i]).TranslatePoint(new(((FrameworkElement)row.Children[i]).ActualWidth / 2, 0), this).X - middle)));
        row.Active = true;
    }

    public override bool OnNav(Nav key)
    {
        if (key is Nav.Up or Nav.Down) { var was = _at; Go(_at + (key == Nav.Up ? -1 : 1)); if (was != _at) Sounds.Play(Cue.Move); return key == Nav.Down || was != _at; }
        return _rows[_at].OnNav(key);
    }
}

/// <summary>Things one could ask at this time of the year and the day.</summary>
internal static class Ideas
{
    public static List<string> For(DateTime now)
    {
        var all = new List<string>();
        switch (now.Month, now.Day)
        {
            case (12, < 27): all.AddRange(["Give me a christmas vibe", "A christmas film nobody talks about"]); break;
            case (12, >= 27) or (1, 1): all.AddRange(["Something for New Year's Eve", "The best I missed this year"]); break;
            case (10, > 14): all.AddRange(["Something spooky, but not too scary", "A halloween game night"]); break;
            case (>= 6 and <= 8, _): all.AddRange(["Something that feels like summer", "A road trip film"]); break;
            default: all.AddRange(["Surprise me", "A film everybody should have seen"]); break;
        }
        all.AddRange(now.Hour switch
        {
            < 5 or >= 22 => ["Something calm to fall asleep to", "A short episode before bed"],
            < 12 => ["Music for a slow morning", "Something good for breakfast"],
            < 18 => ["Something for the whole family", "A game for two on the couch"],
            _ => ["Something funny under two hours", "A series I can't stop watching"],
        });
        all.AddRange(["Hidden gems in my library", "Something cozy in the background"]);
        return all;
    }
}
