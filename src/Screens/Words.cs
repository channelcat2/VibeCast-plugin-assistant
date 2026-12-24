using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace VibeCast.Assist.Screens;

/// <summary>
/// An answer that writes itself. It comes from the service in lumps, and is let out word by word at an even pace that hurries when much is waiting,
/// so it reads smoothly. Each word fades in by itself.
/// </summary>
internal sealed class Words : WrapPanel
{
    private readonly StringBuilder _piece = new();
    private readonly Queue<(string Text, bool Bold, bool Space)> _waiting = new();
    private readonly DispatcherTimer _tick = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly double _size;
    private bool _bold;
    private (string Text, bool Bold)? _held; // Bold ends or begins right after it, and only what follows says whether a space does.

    public Words(double size, double width)
    {
        (_size, MaxWidth, HorizontalAlignment) = (size, width, HorizontalAlignment.Left);
        _tick.Tick += (_, _) => Next();
        Unloaded += (_, _) => Rush();
    }

    public bool Any => Children.Count > 0 || _waiting.Count > 0 || _piece.Length > 0;
    /// <summary>All that came is on the screen, and whether that is so changed.</summary>
    public event Action? Written;

    public void Add(string text)
    {
        foreach (var c in text)
        {
            if (c == '*')
            {
                if (_piece.Length == 0 || _piece[^1] != '*') { _piece.Append(c); continue; }
                _piece.Length--;
                if (Take() is { } s) { Free(false); _held = (s, _bold); }
                _bold = !_bold;
                continue;
            }
            if (c == '\n') { Cut(); if (Children.Count + _waiting.Count > 0) _waiting.Enqueue(("\n", false, false)); }
            else if (char.IsWhiteSpace(c)) Cut();
            else { _piece.Append(c); if (c >= 0x2E80 && !char.IsSurrogate(c)) Cut(false); } // Chinese and Japanese are written without spaces.
        }
        if (!_tick.IsEnabled && _waiting.Count > 0) { Next(); _tick.Start(); }
    }

    /// <summary>Nothing more comes.</summary>
    public void End()
    {
        Cut();
        if (_waiting.Count == 0) Written?.Invoke(); else _tick.Start();
    }

    private string? Take()
    {
        var s = _piece.ToString().Trim('*', '`', '#');
        _piece.Clear();
        return s.Length > 0 ? s : null;
    }

    private void Free(bool space)
    {
        if (_held is { } h) _waiting.Enqueue((h.Text, h.Bold, space));
        _held = null;
    }

    private void Cut(bool space = true)
    {
        var s = Take();
        Free(s is null && space);
        if (s is not null) _waiting.Enqueue((s, _bold, space));
    }

    private void Next()
    {
        for (var n = 1 + _waiting.Count / 14; n > 0 && _waiting.TryDequeue(out var w); n--) Put(w.Text, w.Bold, w.Space, true);
        if (_waiting.Count > 0) return;
        _tick.Stop();
        Written?.Invoke();
    }

    private void Rush()
    {
        _tick.Stop();
        while (_waiting.TryDequeue(out var w)) Put(w.Text, w.Bold, w.Space, false);
    }

    private void Put(string text, bool bold, bool space, bool moves)
    {
        if (text == "\n")
        {
            // Fills the rest of the line. Two in a row are one.
            if (Children.Count > 0 && Children[^1] is TextBlock) Children.Add(new Border { Width = MaxWidth, Height = 10 });
            return;
        }
        var t = Ui.Label(text + (space ? " " : ""), _size, bold: bold, maxWidth: MaxWidth);
        t.LineHeight = _size * 1.36;
        Children.Add(t);
        if (!moves) return;
        var up = new TranslateTransform();
        t.RenderTransform = up;
        Ui.Animate(t, OpacityProperty, 1, 320, 0);
        Ui.Animate(up, TranslateTransform.YProperty, 0, 320, 9);
    }
}
