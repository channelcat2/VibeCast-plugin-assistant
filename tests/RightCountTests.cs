using System.Text.Json.Nodes;
using VibeCast.Core;
using Xunit;

namespace VibeCast.Assist;

/// <summary>What is counted goes on by itself, and is right wherever somebody goes.</summary>
public class RightCountTests
{
    private static PopupWish Wish(string json, PopupWish? runs = null) => PopupWish.Read((JsonObject)JsonNode.Parse(json)!, runs)!;

    [Fact]
    public void Every_rule_of_a_drinking_game_moves_its_count()
    {
        // The count is there, and nobody said that the rules move it on.
        var w = Wish("""{"about":"game","rules":[{"when":"Shrek roars","do":"Take a sip","emoji":"🟢"},{"when":"Donkey sings","do":"Take two sips","emoji":"🫏","words":["la la"]}],"counts":[{"name":"Sips","emoji":"🍺","what":"every sip"}]}""");
        Assert.Equal([("Sips", 1), ("Sips", 2)], w.Rules.Select(r => (r.Tally, r.By)));
        Assert.Equal("", Assert.Single(w.Counts).What);
        // Nobody thought of a count at all, or only a rule names it.
        Assert.Equal("Sips", Assert.Single(Wish("""{"about":"game","rules":[{"when":"A","do":"Take a sip","emoji":"🟢"}]}""").Counts).Name);
        w = Wish("""{"about":"game","rules":[{"when":"A","do":"Clap","emoji":"👏","count":"Claps"},{"when":"B","do":"Drink","emoji":"🍺"}]}""");
        Assert.Equal(["Claps", "Sips"], w.Rules.Select(r => r.Tally));
        Assert.Equal(["Claps", "Sips"], w.Counts.Select(c => c.Name));
        // Something else that is counted along stays by itself, and a game without drinks gets no sips.
        w = Wish("""{"about":"game","rules":[{"when":"A","do":"Stand up","emoji":"🧍"}],"counts":[{"name":"Onions","emoji":"🧅","what":"onions that are seen"}]}""");
        Assert.Equal(("", "onions that are seen"), (w.Rules[0].Tally, Assert.Single(w.Counts).What));
    }

    [Fact]
    public void Changed_rules_stay_with_the_count_and_a_count_they_took_out_stays_out()
    {
        var w = Wish("""{"about":"game","rules":[{"when":"A","do":"Take a sip","emoji":"🟢"}]}""");
        var other = Wish("""{"rules":[{"when":"B","do":"Take two sips","emoji":"🟢"}]}""", w);
        Assert.Equal(("Sips", 2), (other.Rules[0].Tally, other.Rules[0].By));
        Assert.Single(other.Counts);
        var none = Wish("""{"counts":[]}""", other);
        Assert.Empty(none.Counts);
        Assert.Empty(Wish("""{"rules":[{"when":"C","do":"Take a sip","emoji":"🟢"}]}""", none).Counts);
    }

    private const string Found = """
        name | Swamp sips
        rule | Somebody says “swamp” | Take a sip | 🐸 | swamp
        rule | Nobody ever says it | Take a sip | 🦉 | owl
        rule | A door slams | Take two sips | 🚪 |
        comes | 0:10:00 | 3 | The door of the hut
        comes | 0:50:00 | 3 | The gate of the castle
        comes | 0:50:30 | 3 | And again
        comes | 1:30:00 | Onions | 2
        comes | 0:20:00 | 1 | Heard anyway
        comes | later | 3 | No time
        comes | 0:20:00 | 9 | No such rule
        """;
    private static readonly PopupWish Game = new(PopupTopic.Game, "Drinking game", "A game")
    {
        Rules = [new("A dragon roars", "Take a sip", "🐉", [])], Counts = [new("Sips", "🍺", "", [], 0, 0), new("Onions", "🧅", "onions they eat", [], 0, 0)],
    };

    [Fact]
    public async Task All_moments_are_there_from_the_beginning()
    {
        var guide = new FakeGuide { Words = (true, [.. Enumerable.Range(0, 120).Select(i => (TimeSpan.FromMinutes(i), i % 30 == 15 ? "My swamp!" : $"Line {i}"))]) };
        var asked = new List<(Brief Brief, string Words)>();
        using var stop = new CancellationTokenSource();
        var by = new Popping(guide, (b, w, _, _) => { lock (asked) asked.Add((b, w)); return Task.FromResult<string?>(b == Popping.Reader ? Found : "0:06:00 | rule | 2 | Twice\n0:06:00 | count | 2 | 1\n0:07:00 | moment | 🎉 | Ha"); }, false, () => false, _ => { }, _ => { }) { Looks = TimeSpan.FromMilliseconds(10), Coming = TimeSpan.FromMinutes(5), Patience = TimeSpan.FromMinutes(5) };
        async Task Until(Func<bool> so) { for (var i = 0; i < 6000 && !so(); i++) await Task.Delay(10); Assert.True(so(), "It never came."); }
        var run = by.Run(Game, stop.Token);
        await Until(() => guide.Popped is [{ } p] && p.All.Any(x => x.Kind == PopupKind.Moment));
        var on = guide.Popped[0];
        int Sum(string tally) => on.All.Where(p => p.Tally == tally).Sum(p => p.By);
        // Four times the word, and three doors with two each. One comes too soon after another for a card, and counts all the same.
        Assert.Equal(4 + 6, Sum("Sips"));
        Assert.Equal(2, Sum("Onions"));
        Assert.Equal(2, on.All.Count(p => p.Title == "Take two sips"));
        // Whoever writes a part isn't asked for them again, and is not believed when it gives some.
        var part = asked.First(a => a.Brief == Popping.Writer).Words;
        Assert.Contains("A door slams: Take two sips (heard)", part);
        Assert.Contains("Onions: (heard)", part);

        // A new count is right from the beginning, and the other one isn't touched.
        by.Change(by.Wish with { Counts = [.. by.Wish.Counts, new("Swamps", "🐸", "", ["swamp"], 0, 0)] }, []);
        await Until(() => Sum("Swamps") == 4 && Sum("Sips") == 10 && Sum("Onions") == 2);
        stop.Cancel();
        try { await run; } catch (OperationCanceledException) { }
    }

    private readonly List<string> _told = [];
    private Popping? _by;
    private async Task<FakeGuide> Play(FakeGuide guide, PopupWish wish, string? read, Func<FakeGuide, bool> so, Action<FakeGuide>? each = null)
    {
        using var stop = new CancellationTokenSource();
        var by = new Popping(guide, (b, _, _, _) => Task.FromResult(b == Popping.Reader ? read : "none"), false, () => false, _ => { }, _told.Add) { Looks = TimeSpan.FromMilliseconds(10), Coming = TimeSpan.FromMilliseconds(100), Patience = TimeSpan.FromMinutes(5) };
        by.Reads = TimeSpan.FromHours(1); // Until a test says that they were read.
        _by = by;
        var run = by.Run(wish, stop.Token);
        for (var i = 0; i < 6000 && !so(guide); i++) { each?.Invoke(guide); await Task.Delay(10); }
        Assert.True(so(guide), "It never came.");
        stop.Cancel();
        try { await run; } catch (OperationCanceledException) { }
        return guide;
    }
    private static FakeGuide Talking => new() { Words = (true, [.. Enumerable.Range(0, 120).Select(i => (TimeSpan.FromMinutes(i), i % 30 == 15 ? "My swamp!" : $"Line {i}"))]) };

    [Fact]
    public async Task The_rules_come_until_they_were_seen()
    {
        var places = new List<TimeSpan>();
        var (step, wait) = (0, 0);
        await Play(Talking, Game, Found, _ => step == 5, g =>
        {
            if (g.Popped is not [{ } on] || on.All.Find(p => p.Kind == PopupKind.Rules) is not { } rules) return;
            if (places.Count == 0 || places[^1] != rules.At) places.Add(rules.At);
            switch (step)
            {
                case 0: on.At = TimeSpan.FromMinutes(20); step++; break; // Skipped before they came up.
                case 1 when rules.At > TimeSpan.FromMinutes(20): on.At = rules.At + TimeSpan.FromSeconds(1); step++; break; // Now they are up,
                case 2 when ++wait == 5: on.At = TimeSpan.FromMinutes(40); step++; break; // and somebody skips at once.
                case 3 when rules.At > TimeSpan.FromMinutes(40): on.At = rules.At + TimeSpan.FromSeconds(1); _by!.Reads = TimeSpan.Zero; step++; break;
                case 4 when _by!.RulesSeen: on.At = TimeSpan.FromMinutes(60); (step, wait) = (6, 0); break; // Read. They don't come again.
                case 6 when ++wait == 50: step = 5; break;
            }
        });
        Assert.Equal([5, 20, 40], places.Select(p => (int)p.TotalMinutes));
        Assert.Empty(_told);
    }

    [Fact]
    public async Task It_says_why_there_is_no_game()
    {
        // Nothing to read in a film from Plex.
        var guide = await Play(new FakeGuide { Words = (false, []) }, Game, null, g => g.Popped is [{ Open: false }]);
        Assert.Equal("I can't make a game out of this: it has no subtitles that I can read, so I couldn't tell when something happens.", Assert.Single(_told));
        // No answer, and a draft of which nothing is ever said.
        _told.Clear();
        var draft = Game with { Rules = [new("Somebody says “owl”", "Take a sip", "🦉", ["owl"])] };
        await Play(Talking, draft, null, g => g.Popped is [{ Open: false }]);
        Assert.Contains("the AI service gave no answer", Assert.Single(_told));
        // What is said in it is kept.
        _told.Clear();
        guide = await Play(Talking, draft with { Rules = [.. draft.Rules, new("Somebody says “swamp”", "Take a sip", "🐸", ["swamp"])] }, null, g => g.Popped is [{ } on] && on.All.Any(p => p.Kind == PopupKind.Rules));
        Assert.Equal("🐸 Somebody says “swamp”: take a sip", guide.Popped[0].All.Find(p => p.Kind == PopupKind.Rules)!.Text);
        Assert.Empty(_told);
    }

    [Fact]
    public async Task The_menu_says_what_it_is_doing()
    {
        var reads = new TaskCompletionSource<string?>();
        var guide = Talking;
        using var stop = new CancellationTokenSource();
        var given = new List<IPopups>();
        var by = new Popping(guide, (b, _, _, _) => b == Popping.Reader ? reads.Task : Task.FromResult<string?>("none"), false, () => false, _ => { }, _told.Add) { Looks = TimeSpan.FromMilliseconds(10), Coming = TimeSpan.FromMilliseconds(100), Patience = TimeSpan.FromMinutes(5), Begins = given.Add };
        var run = by.Run(Game, stop.Token);
        for (var i = 0; i < 6000 && !(guide.Popped.Count > 0 && guide.Popped[0].State.Length > 0); i++) await Task.Delay(10);
        Assert.Contains(guide.Popped[0].State, new[] { "Reading the subtitles…", "Choosing the rules…", "Finding more for the game…" });
        Assert.Same(guide.Popped[0], Assert.Single(given));
        reads.SetResult(Found);
        for (var i = 0; i < 6000 && (guide.Popped[0].State.Length > 0 || !guide.Popped[0].All.Any(p => p.Kind == PopupKind.Rules)); i++) await Task.Delay(10);
        Assert.Equal("", guide.Popped[0].State);
        stop.Cancel();
        try { await run; } catch (OperationCanceledException) { }
    }
}
