using VibeCast.Core;
using Xunit;

namespace VibeCast.Assist;

/// <summary>All of the subtitles are read before a game begins.</summary>
public class ReadAheadTests
{
    private static readonly PopupWish Game = new(PopupTopic.Game, "Drinking game", "A game")
    {
        Rules = [new("Somebody says “dragon”", "Take a sip", "🐉", ["dragon"]), new("Somebody leaves", "Take two sips", "🚪", [])], Counts = [new("Sips", "🍺", "", [], 0, 0)], Amount = "many",
    };
    private const string Better = """
        name | Lantern sips
        rule | Somebody says “lantern” | Take a sip | 🏮 | lantern, lanterns | sound: gulp | count: sips
        rule | Somebody says “owl” | Take a sip | 🦉 | owl
        rule | A door slams | Take two sips | 🚪 | | effect: shake
        scene | 1:10:00 | The lantern goes out
        note | He always loses his keys
        """;
    private readonly FakeGuide _guide = new() { Words = (true, [.. Enumerable.Range(0, 120).Select(i => (TimeSpan.FromMinutes(i), i % 20 == 6 ? "Where is the lantern?" : $"Line {i}"))]) };
    private readonly List<(Brief Brief, string Words)> _asked = [];
    private Popping _by = null!;

    private async Task<IReadOnlyList<Popup>> Until(PopupWish wish, Func<bool> so, Func<string, Task<string?>>? read = null, TimeSpan? patience = null)
    {
        using var stop = new CancellationTokenSource();
        _by = new(_guide, (b, w, _, _) => { lock (_asked) _asked.Add((b, w)); return b == Popping.Reader ? (read ?? (_ => Task.FromResult<string?>(Better)))(w) : Task.FromResult<string?>("none"); }, false, () => false, _ => { }, _ => { })
            { Looks = TimeSpan.FromMilliseconds(10), Patience = patience ?? TimeSpan.FromMinutes(5), Coming = TimeSpan.FromMinutes(5) };
        var run = _by.Run(wish, stop.Token);
        for (var i = 0; i < 6000 && !so(); i++) { if (run.IsCompleted) await run; await Task.Delay(10); }
        var was = so();
        stop.Cancel();
        try { await run; } catch (OperationCanceledException) { }
        Assert.True(was, "It never came.");
        return [.. _guide.Popped[0].All];
    }
    private bool Writes => _asked.Any(a => a.Brief == Popping.Writer);

    [Fact]
    public async Task The_rules_go_by_what_is_said_in_all_of_it()
    {
        var all = await Until(Game, () => Writes);
        Assert.Equal(Popping.Reader, _asked[0].Brief);
        Assert.Contains("Line 0", _asked[0].Words);
        Assert.Contains("Line 119", _asked[0].Words);
        Assert.Contains("[dragon], heard 0 times", _asked[0].Words);
        // Shown once, and as they were chosen. Nobody ever says "owl".
        var rules = Assert.Single(all, p => p.Kind == PopupKind.Rules);
        Assert.Equal("Lantern sips", rules.Title);
        Assert.Equal(["🏮 Somebody says “lantern”: take a sip", "🚪 A door slams: take two sips"], rules.Text.Split('\n'));
        // For all of it at once.
        var heard = all.Where(p => p.Kind == PopupKind.Game).ToList();
        Assert.Equal([6, 26, 46, 66, 86, 106], heard.Select(p => (int)p.At.TotalMinutes));
        Assert.All(heard, p => Assert.Equal(("Sips", "gulp"), (p.Tally, p.Sound)));
        // Whoever writes a part knows what it is about, and that it is a secret.
        var part = _asked.First(a => a.Brief == Popping.Writer).Words;
        Assert.Contains("never tell or hint at it:\nscene | 1:10:00 | The lantern goes out\nnote | He always", part);
        Assert.DoesNotContain("Line 119", part);
    }

    [Fact]
    public async Task Their_own_rules_stay()
    {
        var all = await Until(Game with { Own = true }, () => Writes);
        Assert.Contains("dragon", Assert.Single(all, p => p.Kind == PopupKind.Rules).Text);
        Assert.Contains("give none", _asked.First(a => a.Brief == Popping.Reader).Words);
    }

    [Theory, InlineData(null), InlineData("I can't do that."), InlineData("rule | Only one | Take a sip | 🍺 | lantern")]
    public async Task Without_a_good_answer_the_draft_is_played(string? answer) =>
        Assert.Equal("🚪 Somebody leaves: take two sips", Assert.Single(await Until(Game, () => Writes, _ => Task.FromResult(answer)), p => p.Kind == PopupKind.Rules).Text); // Nobody ever says "dragon".

    [Fact]
    public async Task Nobody_waits_for_it_without_end()
    {
        var never = new TaskCompletionSource<string?>();
        Assert.Contains("Somebody leaves", Assert.Single(await Until(Game, () => Writes, _ => never.Task, TimeSpan.FromMilliseconds(200)), p => p.Kind == PopupKind.Rules).Text);
    }

    [Fact]
    public async Task What_they_change_meanwhile_counts_more()
    {
        var late = new TaskCompletionSource<string?>();
        var changed = false;
        var all = await Until(Game, () =>
        {
            if (!changed && _asked.Count > 0) { changed = true; _by.Change(_by.Wish with { Rules = [new("Somebody says “line”", "Clap", "👏", ["line"])], Own = true }, []); late.SetResult(Better); }
            return changed && Writes;
        }, _ => late.Task);
        Assert.Equal("👏 Somebody says “line”: clap", Assert.Single(all, p => p.Kind == PopupKind.Rules).Text);
        Assert.Contains(all, p => p.Title == "Clap");
    }

    [Fact]
    public async Task Subtitles_that_come_a_moment_later_are_read_too()
    {
        var words = _guide.Words;
        _guide.Words = (false, []);
        var looks = 0;
        var all = await Until(Game, () => { if (++looks == 3) _guide.Words = words; return Writes; });
        Assert.Equal("Lantern sips", Assert.Single(all, p => p.Kind == PopupKind.Rules).Title);
    }

    [Fact]
    public async Task A_tally_of_words_asks_nobody()
    {
        await Until(new(PopupTopic.Tally, "Tally", "Count") { Counts = [new("Lanterns", "🏮", "", ["lantern"], 0, 0)] }, () => _guide.Popped is [{ All.Count: 6 }]);
        Assert.Empty(_asked);
    }

    [Fact]
    public void What_goes_on_for_hours_is_thinned_out()
    {
        var text = Popping.Reading(Game, new("App", "Title", null, true, default, default), ScreenStory.None, [.. Enumerable.Range(0, 20000).Select(i => (TimeSpan.FromSeconds(i), $"This is line number {i}."))], true);
        Assert.InRange(text.Length, 120_000, 170_000);
        Assert.Contains("number 19999.", text);
    }
}
