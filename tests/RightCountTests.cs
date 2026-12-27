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
}
