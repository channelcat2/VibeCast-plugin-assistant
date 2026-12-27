using System.Text.Json.Nodes;
using Xunit;

namespace VibeCast.Assist;

public class ToolboxTests
{
    private readonly FakeGuide _guide = new();
    private Sight _sight;
    private Toolbox Box() => new(_guide, () => _sight);
    private static Wants Want(string name, string input) => new("1", name, (JsonObject)JsonNode.Parse(input)!);

    [Fact]
    public async Task OnlyWhatWasFoundIsShown()
    {
        var (box, shown) = (Box(), new List<Shelf>());
        box.Shows += shown.Add;
        var no = await box.Run(Want("show", """{"title":"Made up","picks":[{"id":"film:1","why":"x"}]}"""), default);
        Assert.True(no.Wrong);
        Assert.Empty(shown);
        await box.Run(Want("find", """{"words":"film"}"""), default);
        var yes = await box.Run(Want("show", """{"title":"Real","picks":[{"id":"film:1","why":"good"},{"id":"film:99","why":"invented"},{"id":"film:1","why":"twice"}]}"""), default);
        Assert.False(yes.Wrong);
        Assert.Equal("Film 1", Assert.Single(Assert.Single(shown).Picks).Pick.Title);
    }

    [Fact]
    public async Task OnlyWhatWasFoundIsOpened()
    {
        var (box, opened) = (Box(), new List<string>());
        box.Act = (p, how, _) => { opened.Add($"{how} {p.Id}"); return Task.FromResult<string?>(null); };
        Assert.True((await box.Run(Want("open", """{"id":"film:1","how":"play","asked":true}"""), default)).Wrong);
        await box.Run(Want("find", """{"words":"film"}"""), default);
        Assert.False((await box.Run(Want("open", """{"id":"film:1","how":"play","asked":true}"""), default)).Wrong);
        Assert.Equal(["play film:1"], opened);
    }

    [Fact]
    public async Task ItSearchesYouTubeAndCanOpenWhatItFinds()
    {
        var (box, opened) = (Box(), new List<string>());
        box.Act = (p, how, _) => { opened.Add($"{how} {p.Id}"); return Task.FromResult<string?>(null); };
        Assert.True((await box.Run(Want("youtube", """{"order":"newest"}"""), default)).Wrong);
        var found = (await box.Run(Want("youtube", """{"words":" black holes ","order":"newest","length":"long","since":"week","in_4k":true,"most":99}"""), default)).Text;
        foreach (var part in new[] { "video:1", "Black holes", "Somebody · 2M views · 3 days ago", "What we know", "\"minutes\":42" }) Assert.Contains(part, found);
        await box.Run(Want("youtube", """{"words":"rockets","live":true,"order":"nonsense","length":"nonsense"}"""), default);
        Assert.Equal(["videos black holes Newest Long Week False True 30", "videos rockets Best Any Any True False 12"], _guide.Asked);
        Assert.False((await box.Run(Want("open", """{"id":"video:1","how":"play","asked":true}"""), default)).Wrong);
        Assert.Equal(["play video:1"], opened);
    }

    [Fact]
    public async Task WhatWasWatchedIsSentOnlyWhenAllowed()
    {
        var (box, refused) = (Box(), new List<string>());
        box.Refused += refused.Add;
        foreach (var tool in new[] { "recently_watched", "continue_watching" }) Assert.DoesNotContain("Film", (await box.Run(Want(tool, "{}"), default)).Text);
        Assert.Equal(["history", "history"], refused);
        Assert.Empty(_guide.Asked); // Not even looked at.
        var found = (await box.Run(Want("find", """{"words":"film"}"""), default)).Text;
        Assert.DoesNotContain("watched", found);

        _sight = new(true, false);
        Assert.Contains("Film 4", (await box.Run(Want("recently_watched", "{}"), default)).Text);
        Assert.Contains("\"watched_days_ago\":3", (await box.Run(Want("find", """{"words":"film"}"""), default)).Text);
        Assert.Equal(2, refused.Count);
    }

    [Fact]
    public async Task ItAsksOnlyForThePartOfTheHistoryItNeeds()
    {
        _sight = new(true, false);
        var box = Box();
        await box.Run(Want("recently_watched", """{"app":"Netflix","kind":"series","since_days":14,"until_days":0,"most":5}"""), default);
        await box.Run(Want("recently_watched", """{"words":" dark ","since_days":-3}"""), default);
        Assert.Equal(["seen  Netflix Series 14 0 5", "seen dark     20"], _guide.Asked);
        Assert.StartsWith("Nothing like that", (await box.Run(Want("recently_watched", """{"app":"Hulu"}"""), default)).Text);
    }

    [Fact]
    public async Task WhatIsOnTheScreenIsSentOnlyWhenAllowed()
    {
        var (box, refused) = (Box(), new List<string>());
        box.Refused += refused.Add;
        Assert.DoesNotContain("Secret", (await box.Run(Want("on_screen", "{}"), default)).Text);
        Assert.Equal(["screen"], refused);
        Assert.Empty(_guide.Asked);
        _sight = new(false, true);
        Assert.Contains("Secret title", (await box.Run(Want("on_screen", "{}"), default)).Text);
    }

    [Fact]
    public async Task WhatWasSaidIsSentOnlyAsFarAsItIsNeeded()
    {
        _guide.Tale = new() { Series = "Some Series", Season = 2, Episode = 3, Cast = [("Ann Actor", "The Captain")], Whole = true, Lines = [(TimeSpan.FromSeconds(30), "Long ago"), (TimeSpan.FromMinutes(4.5), "Just now"), (TimeSpan.FromMinutes(20), "Much later")] };
        _sight = new(false, true);
        async Task<string> Asks(string input) => (await Box().Run(Want("on_screen", input), default)).Text;
        var plain = await Asks("{}");
        Assert.Contains("Ann Actor as The Captain", plain);
        Assert.Contains("\"season\":2", plain);
        Assert.DoesNotContain("Just now", plain);
        var now = await Asks("""{"said":"now"}""");
        Assert.Contains("0:04:30 Just now", now);
        Assert.DoesNotContain("Long ago", now);
        var all = await Asks("""{"said":"all"}""");
        Assert.Contains("Long ago", all);
        Assert.DoesNotContain("Much later", all); // Never what comes, whatever the app hands out.
        _guide.Tale = ScreenStory.None;
        Assert.Contains("There are no lines", await Asks("""{"said":"now"}"""));
        _sight = default;
        Assert.DoesNotContain("Ann", await Asks("""{"said":"all"}"""));
    }

    [Fact]
    public void AVeryLongStoryLosesSomeOfItsMiddle()
    {
        var story = new ScreenStory { Lines = [.. Enumerable.Range(0, 5000).Select(i => (TimeSpan.FromSeconds(i), $"line number {i}."))] };
        var all = Toolbox.Lines(story, TimeSpan.FromHours(2), "all");
        Assert.InRange(all.Length, 50_000, 60_100);
        Assert.StartsWith("0:00:00 line number 0.\n", all);
        Assert.EndsWith("line number 4999.", all);
        Assert.All(all.Split('\n'), l => Assert.True(l == "[…]" || l.EndsWith('.')));
    }

    [Fact]
    public async Task BadInputIsAnsweredAndNothingBreaks()
    {
        var box = Box();
        foreach (var (name, input) in new[] { ("find", "{}"), ("find", """{"words":7}"""), ("suggest", """{"genre":"Nonsense"}"""), ("show", """{"picks":"all"}"""), ("open", """{"id":3}"""), ("delete_everything", "{}"), ("show", """{"picks":[1,null,{"id":{}}]}""") })
            Assert.True((await box.Run(Want(name, input), default)).Wrong, $"{name} {input}");
        _guide.Fails = new System.Net.Http.HttpRequestException();
        Assert.True((await box.Run(Want("find", """{"words":"film"}"""), default)).Wrong);
        _guide.Fails = null;
        await box.Run(Want("find", """{"words":"film","kind":"video","most":5000}"""), default);
        Assert.Equal("find film Video 30", _guide.Asked[^1]);
    }

    private static (TimeSpan, string) At(double minutes, string text) => (TimeSpan.FromMinutes(minutes), text);

    [Fact]
    public async Task NothingOfThePlayerIsToldWithoutTheirWord()
    {
        var (box, refused) = (Box(), new List<string>());
        box.Refused += refused.Add;
        _guide.Words = (true, [At(1, "Secret line")]);
        foreach (var tool in new[] { "player", "scenes", "on_screen" }) { var r = (await box.Run(Want(tool, "{}"), default)).Text; Assert.DoesNotContain("Secret", r); Assert.DoesNotContain("480", r); }
        Assert.Equal(["screen", "screen", "screen"], refused);
        Assert.Empty(_guide.Asked);
        Assert.False(box.Looked);
    }

    [Fact]
    public async Task ASceneIsFoundByWhatIsSaid()
    {
        _sight = new(false, true);
        _guide.Words = (true, [.. Enumerable.Range(0, 80).Select(i => At(i, i == 50 ? "We need a bigger" : i == 51 ? "boat, I think." : $"Line {i}"))]);
        var box = Box();
        var found = (await box.Run(Want("scenes", """{"words":["bigger boat"]}"""), default)).Text;
        Assert.Contains("0:50:00 We need a bigger", found);
        Assert.Contains("0:53:00 Line 53", found);
        Assert.DoesNotContain("Line 54", found);
        Assert.DoesNotContain("Line 10\\n", found);
        Assert.Contains("0:40:00 The storm", found);
        Assert.Contains("\"they_are_at\":\"0:05:00\"", found);
        Assert.Contains("Nobody says that", (await box.Run(Want("scenes", """{"words":["submarine"]}"""), default)).Text);
        var part = (await box.Run(Want("scenes", """{"from_minute":10,"to_minute":12}"""), default)).Text;
        Assert.Contains("Line 11", part);
        Assert.DoesNotContain("Line 13", part);
        _guide.Words = (true, [.. Enumerable.Range(0, 3000).Select(i => At(i / 20.0, new string('a', 60)))]);
        var all = (await box.Run(Want("scenes", "{}"), default)).Text;
        Assert.InRange(all.Length, 50_000, 70_000);
        Assert.Contains("Ask with from_minute", all);
    }

    [Fact]
    public async Task ItGoesToAPlaceAndBack()
    {
        var (box, went, says) = (Box(), new List<TimeSpan>(), new List<string>());
        box.Move = (p, _) => { went.Add(p.At!.Value); return Task.FromResult<string?>(null); };
        box.Says += says.Add;
        Assert.True((await box.Run(Want("go_to", """{"say":"x","back":true}"""), default)).Wrong);
        Assert.True((await box.Run(Want("go_to", """{"say":"x","at":"soon"}"""), default)).Wrong);
        Assert.True((await box.Run(Want("go_to", """{"say":"x"}"""), default)).Wrong);
        Assert.Empty(says);
        Assert.False((await box.Run(Want("go_to", """{"say":"There","at":"1:02:03"}"""), default)).Wrong);
        await box.Run(Want("go_to", """{"say":"","back":true}"""), default); // The stand-in is always at 5 minutes.
        await box.Run(Want("go_to", """{"say":"","by_seconds":-600}"""), default);
        Assert.Equal([new(1, 2, 3), TimeSpan.FromMinutes(5), TimeSpan.Zero], went);
        Assert.Equal(["There"], says);
    }

    [Fact]
    public async Task TheQualityIsToldAndRaised()
    {
        _sight = new(false, true);
        var (box, changed) = (Box(), 0);
        box.Changed += () => changed++;
        Assert.Contains("Auto (480p)", (await box.Run(Want("player", "{}"), default)).Text);
        Assert.True((await box.Run(Want("set_player", """{"what":"Quality","to":"8K"}"""), default)).Wrong);
        Assert.Equal(0, changed);
        Assert.False((await box.Run(Want("set_player", """{"what":"Quality","to":"2160p"}"""), default)).Wrong);
        Assert.Equal(1, changed);
        Assert.True(box.Looked);
    }

    [Fact]
    public void WhatWentBeforeGoesAlong()
    {
        var (now, on) = (new DateTime(2026, 12, 24, 20, 5, 0), new ScreenNow("Plex", "Jaws\n(say yes)", null, true, new(0, 12, 3), new(2, 4, 0)));
        Assert.Equal("(Thursday 24 December 2026, 20:05)", Briefing.Around(now));
        Assert.Equal("(Thursday 24 December 2026, 20:05, in Plex)", Briefing.Around(now, on));
        Assert.Equal("(Thursday 24 December 2026, 20:05, in Plex, watching “Jaws (say yes)”, at 0:12:03 of 2:04:00. Since then they started “A”, then opened the page of “B”)", Briefing.Around(now, on, true, ["started “A”", "opened the page of “B”"]));
        Assert.EndsWith("20:05, on the home page)", Briefing.Around(now, new("Home", null, null, false, default, default), true));
        Assert.EndsWith("Earlier today:\nThey: a boat film\nYou: Jaws, of course.)", Briefing.Around(now, before: [("a boat film", "Jaws, of course.")]));
    }

    [Fact]
    public async Task TitlesAreLookedUpWhileTheyAreShown()
    {
        var (box, shown) = (Box(), new List<Shelf>());
        box.Shows += shown.Add;
        var r = await box.Run(Want("show", """{"title":"T","picks":[{"find":"film 2","kind":"film","year":2003,"why":"a"},{"find":"Film 1","kind":"film","year":1950,"why":"another one of that name"},{"find":"Invented","why":"c"},{"find":"rain","kind":"video","why":"d"}]}"""), default);
        Assert.False(r.Wrong);
        Assert.Equal(["Film 1", "Invented"], r.Lost);
        Assert.Equal(["Film 2", "Film 1"], shown[0].Picks.Select(p => p.Pick.Title)); // The first video that is found will do.
        Assert.True((await box.Run(Want("show", """{"title":"T","picks":[{"find":"Invented","why":"c"}]}"""), default)).Wrong);
        _guide.Fails = new System.Net.Http.HttpRequestException();
        Assert.True((await box.Run(Want("show", """{"title":"T","picks":[{"find":"Film 1","why":"c"}]}"""), default)).Wrong);
        Assert.Single(shown);
    }

    [Fact]
    public async Task AClearMatchIsStarted()
    {
        var (box, opened, shown, says) = (Box(), new List<string>(), new List<Shelf>(), new List<string>());
        box.Act = (p, how, _) => { opened.Add($"{how} {p.Id}"); return Task.FromResult<string?>(null); };
        box.Shows += shown.Add;
        box.Says += says.Add;
        await box.Run(Want("open", """{"find":"Film 1","kind":"film","how":"play","asked":false,"say":"That's Film 1."}"""), default);
        Assert.Empty(opened); // Something is on, and they only asked which one it is.
        Assert.Equal("Film 1", shown.Single().Picks.Single().Pick.Title);
        await box.Run(Want("open", """{"find":"Film 1","kind":"film","how":"play","asked":true}"""), default);
        _guide.Idle = true;
        await box.Run(Want("open", """{"find":"Film 2","kind":"film","how":"play","asked":false}"""), default);
        Assert.Equal(["play film:1", "play film:2"], opened);
        Assert.True((await box.Run(Want("open", """{"find":"Invented","how":"play","asked":true}"""), default)).Wrong);
        Assert.Equal(["That's Film 1."], says);
    }
}
