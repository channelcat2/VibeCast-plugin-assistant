using System.Text.Json.Nodes;
using VibeCast.Core;
using Xunit;

namespace VibeCast.Assist;

public class PoppingTests
{
    private static readonly PopupRule Magic = new("Somebody says “magic”", "Take a sip", "🍺", ["magic"]), Leaves = new("Somebody leaves", "Take two sips", "🚪", []);
    private static readonly PopupWish Game = new(PopupTopic.Game, "Drinking game", "A game") { Rules = [Magic, Leaves], Amount = "many" };
    private static readonly PopupWish Facts = new(PopupTopic.Facts, "Facts", "Facts") { Amount = "many" };
    private static TimeSpan T(string t) => Toolbox.Time(t)!.Value;

    private readonly FakeGuide _guide = new();
    private readonly List<(Brief Brief, string Words)> _asked = [];
    private readonly List<string> _told = [];
    private Func<string, string?> _answers = _ => "none";
    private readonly List<int> _pictures = [];
    private bool _sees;
    private Popping _by = null!;
    private Popping Make(bool internet = false) => new(_guide, (b, w, p, _) => { lock (_asked) { _asked.Add((b, w)); _pictures.Add(p.Count); } return Task.FromResult(_answers(w)); }, internet, () => _sees, _ => { }, _told.Add) { Looks = TimeSpan.FromMilliseconds(10) };

    /// <summary>Runs until this is so, and then ends it.</summary>
    private async Task Until(PopupWish wish, Func<bool> so, bool internet = false)
    {
        using var stop = new CancellationTokenSource();
        var run = (_by = Make(internet)).Run(wish, stop.Token);
        for (var i = 0; i < 6000 && !so(); i++) { if (run.IsCompleted) await run; await Task.Delay(10); }
        var was = so();
        stop.Cancel();
        try { await run; } catch (OperationCanceledException) { }
        Assert.True(was, "It never came.");
        Assert.All(_guide.Popped, p => Assert.False(p.Open));
    }

    [Fact]
    public void Lines_become_popups_of_their_kind()
    {
        var wish = Game with { Here = "In the series", There = "In the film" };
        var all = Popping.Read("""
            Here they are:
            0:05:10 | rule | 2 | He slams the door
            0:05:11 | rule | 1 | is heard already
            0:05:12 | rule | 9 | no such rule
            - 0:06:00 | fact | 🎬 | One take | **Shot** in a single night
            0:07:00 | difference | 🔀 | The letter | An owl brings it | It comes by post
            0:07:30 | difference | 🔀 | Half of it | Only here
            0:08:00 | moment | 🎉 |
            0:59:00 | fact | 🎬 | Late | Not in this part
            nonsense
            """, wish, T("0:05:00"), T("0:10:00"));
        Assert.Equal([PopupKind.Game, PopupKind.Fact, PopupKind.Difference, PopupKind.Moment], all.Select(p => p.Kind));
        Assert.Equal(("🚪", "Take two sips", "He slams the door"), (all[0].Emoji, all[0].Title, all[0].Text));
        Assert.Equal("Shot in a single night", all[1].Text);
        Assert.Equal(("An owl brings it", "It comes by post", "In the series", "In the film"), (all[2].Text, all[2].Other, all[2].HereName, all[2].OtherName));
    }

    [Fact]
    public void Lines_can_have_effects_sounds_and_places()
    {
        var wish = Game with { Counts = [new("Spells", "🪄", "Somebody casts a spell", [], 10, 0), new("Magic", "✨", "", ["magic"], 0, 0)] };
        var looks = new Dictionary<Popup, string>();
        var all = Popping.Read("""
            0:05:01 | effect | 🎆 | effect: fireworks | sound: big_win
            0:05:02 | effect | 🎆 | effect: no_such_thing
            0:05:03 | count | 1 | 2
            0:05:04 | count | 2 | 1
            0:05:05 | fact | 🦉 | The owl | It is a real one | effect: circle | at: the owl on the shelf
            0:05:06 | moment | 👑 | | at: 0.25, 0.5
            """, wish, T("0:05:00"), T("0:10:00"), looks);
        Assert.Equal([PopupKind.Effect, PopupKind.Count, PopupKind.Fact, PopupKind.Moment], all.Select(p => p.Kind));
        Assert.Equal(("fireworks", "big_win"), (all[0].Effect, all[0].Sound));
        Assert.Equal(("Spells", 2), (all[1].Tally, all[1].By));
        Assert.Equal("the owl on the shelf", Assert.Single(looks).Value);
        Assert.Equal((0.25, 0.5), (all[3].X, all[3].Y));
        Assert.Null(Popping.Spot("none"));
    }

    [Fact]
    public async Task Every_word_is_counted_and_nobody_is_asked()
    {
        _guide.Words = (true, [(T("0:05:20"), "Magic, magic!"), (T("0:05:21"), "More magic."), (T("0:05:30"), "Nothing."), (T("0:50:00"), "The magical end.")]);
        await Until(new(PopupTopic.Tally, "Tally", "Count it") { Counts = [new("Magic", "✨", "", ["magic"], 5, 0)] }, () => _guide.Popped is [{ All.Count: 3 }]);
        Assert.Equal([2, 1, 1], _guide.Popped[0].All.Select(p => p.By));
        Assert.Equal(5, Assert.Single(_guide.Popped[0].Tallies).Goal);
        Assert.Empty(_asked);
    }

    [Fact]
    public async Task A_rule_counts_also_when_its_card_has_no_room()
    {
        _guide.Words = (true, [(T("0:05:20"), "Magic!"), (T("0:05:24"), "Magic."), (T("0:50:00"), "Bye")]);
        await Until(Game with { Rules = [Magic with { Tally = "Sips", By = 2 }], Counts = [new("Sips", "🍺", "", [], 0, 0)] }, () => _asked.Count > 0);
        Assert.Equal([PopupKind.Game, PopupKind.Count], _guide.Popped[0].All.Where(p => p.Tally == "Sips").Select(p => p.Kind));
        Assert.All(_guide.Popped[0].All.Where(p => p.Tally == "Sips"), p => Assert.Equal(2, p.By));
    }

    [Fact]
    public async Task Places_are_found_in_the_very_picture()
    {
        (_sees, _guide.HasFrames) = (true, true);
        _guide.Words = (true, [(T("0:05:20"), "An owl"), (T("0:50:00"), "Bye")]);
        _answers = w => w.StartsWith("1 | ", StringComparison.Ordinal) ? "1 | 0.71 0.40\n2 | none" : "0:05:20 | fact | 🦉 | The owl | It is a real one | effect: circle | at: the owl\n0:06:30 | fact | 🎩 | The hat | It was lost | effect: arrow | at: the hat";
        await Until(Facts, () => _guide.Popped is [{ All.Count: > 1 }]);
        var all = _guide.Popped[0].All;
        Assert.Equal((0.71, 0.40, "circle"), (all[0].X, all[0].Y, all[0].Effect));
        Assert.Equal((null, ""), (all[1].X, all[1].Effect));
        Assert.Equal("1 | the owl\n2 | the hat", _asked[1].Words);
        Assert.Equal(2, _pictures[1]);
        Assert.InRange(_pictures[0], 4, 36);
        Assert.False(_guide.Framed[0].Sharp);
        Assert.True(_guide.Framed[1].Sharp);
    }

    [Fact]
    public async Task No_picture_goes_out_unless_it_is_allowed()
    {
        _guide.HasFrames = true;
        _guide.Words = (true, [(T("0:05:20"), "An owl"), (T("0:50:00"), "Bye")]);
        _answers = _ => "0:05:20 | fact | 🦉 | The owl | It is a real one | effect: circle | at: the owl";
        await Until(Facts, () => _guide.Popped is [{ All.Count: > 0 }]);
        Assert.Empty(_guide.Framed);
        Assert.Equal((null, ""), (_guide.Popped[0].All[0].X, _guide.Popped[0].All[0].Effect));
        var (refused, sight) = (new List<string>(), new Sight(false, true));
        var box = new Toolbox(_guide, () => sight) { Sees = true };
        box.Refused += refused.Add;
        Assert.Empty((await box.Run(new("1", "look_at_picture", []), default)).Pictures);
        Assert.Equal(["pictures"], refused);
        sight = new(false, true, true);
        Assert.Single((await box.Run(new("1", "look_at_picture", []), default)).Pictures);
    }

    [Fact]
    public async Task They_change_when_they_are_asked_to()
    {
        _guide.Words = (true, [.. Enumerable.Range(0, 80).Select(i => (TimeSpan.FromMinutes(i), $"Line {i}"))]);
        _answers = w => w.Contains("about the music", StringComparison.Ordinal) ? "0:07:00 | fact | 🎻 | Music | By an orchestra" : w.Contains("from 0:05:00", StringComparison.Ordinal) ? "0:05:00 | fact | 🎬 | A | One\n0:06:00 | fact | 🎬 | B | Two\n0:08:00 | fact | 🎬 | C | Three\n0:09:30 | fact | 🎬 | D | Four" : "none";
        var step = 0;
        await Until(Facts, () =>
        {
            if (_guide.Popped is not [var on]) return false;
            switch (step)
            {
                case 0 when on.All.Count == 4:
                    on.Last = on.All[0];
                    Assert.Contains("id 1", _by.Latest);
                    Assert.Contains("Still to come", _by.Tell());
                    // One that was wrong comes again as it is now, and another one goes.
                    Assert.Equal(2, _by.Change(_by.Wish, [new(1, false, new() { ["text"] = "One, but right" }), new(2, true, []), new(77, true, [])]));
                    Assert.Equal(["One, but right", "Three", "Four"], on.All.OrderBy(p => p.At).Select(p => p.Text));
                    // Fewer of them: nobody has to write anything.
                    var asked = _asked.Count;
                    _by.Change(_by.Wish with { Amount = "few" }, []);
                    Assert.Equal(["One, but right", "Three"], on.All.OrderBy(p => p.At).Select(p => p.Text));
                    // Something else: what comes is written anew.
                    _by.Change(PopupWish.Read(new() { ["wish"] = "more about the music", ["amount"] = "many" }, _by.Wish)!, []);
                    Assert.DoesNotContain(on.All, p => p.Text == "Three");
                    step++;
                    break;
                case 1: return on.All.Any(p => p.Text == "By an orchestra");
            }
            return false;
        });
        Assert.Contains("Facts", _by.Wish.Wish);
    }

    [Fact]
    public async Task Counts_go_on_when_something_is_changed()
    {
        _guide.Words = (true, [(T("0:05:20"), "Magic!"), (T("0:06:30"), "Owl. Magic."), (T("0:50:00"), "Bye")]);
        var changed = false;
        await Until(new(PopupTopic.Tally, "Tally", "Count it") { Counts = [new("Magic", "✨", "", ["magic"], 0, 0)] }, () =>
        {
            if (_guide.Popped is not [{ All.Count: 2 or 3 } on]) return false;
            if (changed) return on.All.Count == 3;
            Assert.Null(_by.Now(new(TimeSpan.Zero, PopupKind.Count, "", "") { Tally = "magic", By = 3 }));
            Assert.NotNull(_by.Now(new(TimeSpan.Zero, PopupKind.Count, "", "") { Tally = "Owls" }));
            _by.Change(_by.Wish with { Counts = [.. _by.Wish.Counts, new("Owls", "🦉", "", ["owl"], 0, 0)] }, []);
            return !(changed = true);
        });
        Assert.Equal(3, _guide.Popped[0].Counted["magic"]);
        Assert.Equal(2, _guide.Popped[0].Tallies.Count);
        Assert.Equal(["Magic", "Magic", "Owls"], _guide.Popped[0].All.Select(p => p.Tally).Order());
    }

    [Fact]
    public async Task Subtitles_that_come_piece_by_piece_are_used_as_far_as_they_go()
    {
        _guide.Words = (false, [.. Enumerable.Range(0, 60).Select(i => (TimeSpan.FromSeconds(300 + i * 10), i == 12 ? "Magic!" : $"Line {i}"))]);
        await Until(Game, () => _asked.Count > 0);
        Assert.Empty(_told);
        Assert.Equal(T("0:07:01"), Assert.Single(_guide.Popped[0].All, p => p.Kind == PopupKind.Game).At);
        Assert.Contains("from 0:05:00 to 0:10:00", _asked[0].Words);
    }

    [Fact]
    public async Task Rules_come_first_and_words_are_heard_without_asking()
    {
        _guide.Words = (true, [(T("0:06:00"), "It's magic!"), (T("0:06:10"), "Magic, I say."), (T("0:06:40"), "Magical?"), (T("0:08:00"), "More magic.")]);
        _answers = _ => null; // Nobody answers.
        await Until(Game, () => _asked.Count > 0);
        var all = _guide.Popped[0].All;
        Assert.Equal(PopupKind.Rules, all[0].Kind);
        Assert.Equal(2, all[0].Text.Split('\n').Length);
        Assert.Contains("take a sip", all[0].Text);
        // Each comes with a card, for somebody has to know when to drink.
        Assert.Equal([T("0:06:01"), T("0:06:11"), T("0:06:41"), T("0:08:01")], all.Where(p => p.Kind == PopupKind.Game).Select(p => p.At));
    }

    [Fact]
    public async Task A_game_is_up_before_anybody_has_read_all_of_it()
    {
        // Subtitles that are pictures take their time, and so does whoever reads all lines. The rules wait for neither, and the count only for the first.
        var (lines, reads) = (new TaskCompletionSource(), new TaskCompletionSource<string?>());
        _guide.Slow = lines.Task;
        _guide.Words = (true, [(T("0:01:00"), "Magic!"), .. Enumerable.Range(0, 150).Select(i => (TimeSpan.FromSeconds(300 + i * 20), i % 10 == 0 ? "More magic" : i % 10 == 5 ? "Hold the lamp" : $"Line {i}"))]);
        using var stop = new CancellationTokenSource();
        var by = new Popping(_guide, (b, w, _, _) => { if (b != Popping.Reader) return Task.FromResult<string?>("none"); _asked.Add((b, w)); return reads.Task; }, false, () => false, _ => { }, _ => { }) { Looks = TimeSpan.FromMilliseconds(10), Soon = TimeSpan.FromMilliseconds(20) };
        var game = Game with { Rules = [new("Magic is said", "Take a sip", "🍺", ["magic"]) { Tally = "Sips" }, new("Nobody says this", "Take a sip", "🍺", ["zebra"]) { Tally = "Sips" }, new("Somebody leaves", "Take a sip", "🚪", []) { Tally = "Sips" }], Counts = [new("Sips", "🍺", "", [], 0, 0)] };
        int Sips() { try { return _guide.Popped[0].All.Where(p => p.Tally == "Sips" && p.At <= _guide.Popped[0].At).Sum(p => p.By); } catch (InvalidOperationException) { return -1; } } // It is adding some.
        var run = by.Run(game, stop.Token);
        async Task Comes(Func<bool> so) { for (var i = 0; i < 6000 && !so(); i++) await Task.Delay(10); Assert.True(so()); }
        await Comes(() => _guide.Popped.Count > 0 && _guide.Popped[0].All.Any(p => p.Kind == PopupKind.Rules));
        var up = _guide.Popped[0];
        Assert.Equal(3, up.All.Single(p => p.Kind == PopupKind.Rules).Text.Split('\n').Length);
        Assert.StartsWith("Reading the subtitles", up.State);
        Assert.Equal(0, Sips());

        lines.SetResult();
        up.At = T("0:55:10");
        await Comes(() => Sips() == 16); // Each time it was said until here, also before they asked.
        up.At = T("0:05:10");
        Assert.Equal(2, Sips());
        Assert.DoesNotContain("Nobody says this", up.All.Single(p => p.Kind == PopupKind.Rules).Text);
        await Comes(() => _asked.Count == 1);
        Assert.Contains("on their screen already", _asked[0].Words);

        // The new ones are numbered on, and what has no words is found by whoever reads.
        reads.SetResult("rule | The lamp is held | Take a sip | 🪔 | lamp | count: Sips\ncomes | 0:02:00 | 2 | Bo leaves\ncomes | 0:50:00 | 2 | Cy leaves");
        up.At = T("0:55:10");
        await Comes(() => Sips() == 16 + 15 + 2);
        await Comes(() => up.All.Single(p => p.Kind == PopupKind.Rules).Text.Contains("lamp", StringComparison.Ordinal));
        Assert.Equal("", string.Concat(by.Wish.Rules.Where(r => r.When.StartsWith("Nobody", StringComparison.Ordinal)).Select(r => r.When)));
        stop.Cancel();
        try { await run; } catch (OperationCanceledException) { }
    }

    [Fact]
    public async Task What_is_said_all_the_time_is_no_rule()
    {
        // As with "Shrek" in Shrek, which was said 76 times.
        string Line(int i) => i % 2 == 0 ? "Magic" : i % 25 == 1 ? "A lamp" : i % 25 == 3 ? "A camel" : i % 25 == 5 ? "My onion" : $"Line {i}";
        _guide.Words = (true, [.. Enumerable.Range(0, 300).Select(i => (TimeSpan.FromSeconds(i * 18), Line(i)))]);
        _answers = _ => null;
        PopupRule Said(string word) => new($"{word} is said", "Take a sip", "🍺", [word]);
        await Until(Game with { Amount = "some", Rules = [Said("magic"), Said("lamp"), Said("camel"), Said("onion")] }, () => _asked.Count > 0);
        Assert.Equal(["lamp is said", "camel is said", "onion is said"], _by!.Wish.Rules.Select(r => r.When));
        Assert.Equal(22, Popping.Often(_guide.Words.Item2));
    }

    [Fact]
    public async Task It_writes_a_part_at_a_time_and_not_all_of_it()
    {
        _guide.Words = (true, [.. Enumerable.Range(0, 80).Select(i => (TimeSpan.FromMinutes(i), $"Line {i}"))]);
        _answers = w => w.Contains("from 0:05:00", StringComparison.Ordinal) ? "0:05:30 | fact | 🎬 | A | One thing\n0:05:40 | fact | 🎬 | B | Too close" : "0:11:00 | fact | 🎬 | A | One thing\n0:12:00 | fact | 🎬 | C | Another";
        await Until(Facts, () => _asked.Count == 2 && _guide.Popped[0].All.Count == 2);
        Assert.Contains("from 0:05:00 to 0:10:00", _asked[0].Words);
        Assert.Contains("0:07:00 Line 7", _asked[0].Words);
        Assert.DoesNotContain("Line 11", _asked[0].Words);
        Assert.Contains("from 0:10:00 to 0:22:00", _asked[1].Words);
        Assert.Contains("Told already: A", _asked[1].Words);
        // The same fact comes only once.
        Assert.Equal(["One thing", "Another"], _guide.Popped[0].All.Select(p => p.Text));
    }

    [Fact]
    public async Task After_a_leap_it_writes_from_there()
    {
        _guide.Words = (true, [.. Enumerable.Range(0, 90).Select(i => (TimeSpan.FromMinutes(i), $"Line {i}"))]);
        await Until(Facts, () =>
        {
            if (_asked.Count == 2) _guide.Popped[0].At = TimeSpan.FromMinutes(60);
            return _asked.Count >= 3;
        });
        Assert.Contains("from 1:00:00 to 1:05:00", _asked[2].Words);
    }

    [Fact]
    public async Task Differences_are_looked_up_first()
    {
        _guide.Words = (true, [(T("0:05:10"), "Hello"), (T("0:50:00"), "Bye")]);
        _answers = w => w.Contains("Write popups", StringComparison.Ordinal) ? "0:05:20 | difference | 🔀 | Hello | Said here | Not there" : "? | He says hello only here";
        await Until(Facts with { Topic = PopupTopic.Differences }, () => _guide.Popped is [{ All.Count: > 0 }], true);
        Assert.True(_asked[0].Brief.Internet);
        Assert.False(_asked[1].Brief.Internet);
        Assert.Contains("He says hello only here", _asked[1].Words);
    }

    [Fact]
    public async Task Without_subtitles_it_goes_by_what_it_knows_and_says_so()
    {
        _guide.Words = (false, []);
        _answers = _ => "0:30:00 | fact | 🎬 | A | One thing";
        await Until(Facts, () => _told.Count > 0);
        Assert.Contains("about the right time", Assert.Single(_told));
        Assert.Single(_guide.Popped[0].All);
        Assert.Contains("no subtitles", _asked[0].Words);
    }

    [Fact]
    public async Task Words_are_heard_as_they_are_said()
    {
        _guide.Words = (false, [(T("0:04:58"), "Nothing yet")]);
        await Until(Game, () =>
        {
            if (_guide.Popped.Count > 0) _guide.Words = (false, [(T("0:04:58"), "Nothing yet"), (T("0:05:00"), "Magic!")]);
            return _guide.Popped is [{ Shown.Count: > 0 }];
        });
        Assert.Equal("Take a sip", Assert.Single(_guide.Popped[0].Shown).Title);
    }

    [Fact]
    public async Task They_wait_for_the_next_film_and_go_on_with_the_next_episode()
    {
        _guide.Tale = new() { Series = "A series", Season = 1, Episode = 1 };
        _guide.Shows = "Old";
        var looks = 0;
        await Until(Game with { Next = true }, () =>
        {
            if (looks++ == 10) { Assert.Empty(_guide.Popped); _guide.Shows = "New"; }
            if (_guide.Popped.Count == 1) { _guide.Popped[0].At = null; _guide.Shows = "New, the second"; }
            return _guide.Popped.Count == 2;
        });
    }

    [Fact]
    public async Task They_are_for_the_film_that_is_on_when_that_is_opened()
    {
        // The model takes it for something that has to be started. The film goes on, and nothing asks which one is meant.
        _guide.Shows = "Film 1";
        Popping? by = null;
        var (acts, shown) = (new List<string>(), new List<Shelf>());
        using var stop = new CancellationTokenSource();
        Task? run = null;
        var box = new Toolbox(_guide, () => new(false, true))
        {
            Asked = () => "make a drinking game for film 1", Popups = () => by, Act = (p, how, _) => { acts.Add($"{how} {p.Id}"); return Task.FromResult<string?>(null); },
            Pop = w => { by = new(_guide, (_, _, _, _) => Task.FromResult<string?>(null), false, () => false, _ => { }, _ => { }) { Looks = TimeSpan.FromMilliseconds(10) }; run = by.Run(w!, stop.Token); return Task.FromResult<string?>(null); },
        };
        box.Shows += shown.Add;
        Task<Result> Do(string tool, string input) => box.Run(new("1", tool, (JsonObject)JsonNode.Parse(input)!), default);
        await Do("find", """{"words":"film"}""");
        Assert.True((await Do("open", """{"id":"film:1","how":"play","asked":false}""")).Wrong); // Without popups it is told to begin them.
        await Do("popups", """{"about":"game","title":"Sips","wish":"fun","next":true,"rules":[{"when":"Magic","do":"Sip","emoji":"🍺","words":["magic"]}]}""");
        Assert.True(by!.Waits);
        Assert.False((await Do("open", """{"id":"film:1","how":"play","asked":false}""")).Wrong);
        for (var i = 0; i < 6000 && _guide.Popped.Count == 0; i++) await Task.Delay(10);
        Assert.Single(_guide.Popped);
        Assert.False(by.Waits);
        Assert.Empty(acts);
        Assert.Empty(shown);
        stop.Cancel();
        try { await run!; } catch (OperationCanceledException) { }
        // Another film is opened as always.
        by = null;
        await Do("popups", """{"about":"game","title":"Sips","wish":"fun","next":true,"rules":[{"when":"Magic","do":"Sip","emoji":"🍺","words":["magic"]}]}""");
        await Do("open", """{"id":"film:2","how":"play","asked":true}""");
        Assert.Equal(["play film:2"], acts);
    }

    [Fact]
    public async Task The_tool_begins_and_ends_them_only_when_allowed()
    {
        var (sight, got, refused) = (new Sight(), new List<PopupWish?>(), new List<string>());
        var box = new Toolbox(_guide, () => sight) { Pop = w => { got.Add(w); return Task.FromResult<string?>(null); } };
        box.Refused += refused.Add;
        Task<Result> Run(string input) => box.Run(new("1", "popups", (JsonObject)JsonNode.Parse(input)!), default);
        const string game = """{"about":"game","title":"Sips","wish":"fun","rules":[{"when":"Magic","do":"Sip","emoji":"🍺","words":["magic"]}],"say":"Here we go."}""";
        await Run(game);
        Assert.Equal(["screen"], refused);
        Assert.Empty(got);
        sight = new(false, true);
        Assert.True((await Run("""{"about":"game","wish":"no rules"}""")).Wrong);
        Assert.True((await Run(game)).Ends);
        Assert.Equal(("Sips", "magic"), (got[0]!.Name, got[0]!.Rules[0].Words[0]));
        Assert.Contains("Call open", (await Run(game.Replace("\"title\"", "\"next\":true,\"title\"", StringComparison.Ordinal))).Text);
        sight = new();
        await Run("""{"stop":true}""");
        Assert.Null(got[^1]);
    }
}
