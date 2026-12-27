using System.Text.Json.Nodes;
using Xunit;

namespace VibeCast.Assist;

public class LandingTests
{
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);
    private static readonly List<(TimeSpan, string)> Film =
    [
        (S(20), "The boat is ready"), (S(200), "I'm not leaving the boat"), (S(610), "Wilson!"), (S(618), "I'm sorry, Wil"), (S(621), "son, come back"), (S(900), "A boat, a boat"), (S(1500), "He was only a volleyball"),
    ];
    private static readonly Pick Video = new("v1", PickKind.Video, "How to bake bread") { Plays = true };

    [Fact]
    public void TheSceneIsWhereMostOfTheWordsAreSaid()
    {
        Assert.Equal(S(605), Landing.Spot(Film, [], new(null, ["Wilson", "sorry", "boat"])));
        Assert.Equal(S(613), Landing.Spot(Film, [], new(null, ["Wilson, come back", "sorry"]))); // Over two lines.
        Assert.Null(Landing.Spot(Film, [], new(null, ["submarine"])));
        Assert.Equal(S(495), Landing.Spot([.. Enumerable.Range(0, 9).Select(i => (S(500 + i * 5), "Shakespeare, a boy"))], [], new(null, ["Shakespeare"]))); // All in one scene.
        Assert.Null(Landing.Spot([.. Enumerable.Range(0, 50).Select(i => (S(i * 100), "the boat"))], [], new(null, ["boat"]))); // Everywhere is nowhere.
    }

    [Fact]
    public void ATimeThatIsALittleOffIsCorrectedAndAChapterCounts()
    {
        Assert.Equal(S(895), Landing.Spot(Film, [], new(S(880), ["boat"])));
        Assert.Equal(S(300), Landing.Spot([], [(S(0), "Intro"), (S(300), "Shaping the loaf")], new(null, ["shaping"])));
        Assert.Null(Landing.Spot(Film, [], new(S(880), [])));
    }

    [Theory, InlineData("Bread — How to Bake Bread (4K)", true), InlineData("How to bake bread", true), InlineData("Something else", false), InlineData(null, false)]
    public void ItKnowsWhatPlays(string? shown, bool same) => Assert.Equal(same, Landing.Same(shown, Video));

    private static async Task<(Landed How, TimeSpan At)> Go(FakeGuide g, Place place, Pick? pick = null, string? before = null) { g.Runs = true; return await Landing.Go(g, pick ?? Video, place, before, default, TimeSpan.FromMilliseconds(1), 100); }

    [Fact]
    public async Task ItWaitsForItToPlayAndTriesAgainAfterAnAd()
    {
        var g = new FakeGuide { Shows = "Old video", Words = (true, Film), Refuses = 3 };
        var goes = Go(g, new(null, ["Wilson"]), before: "Old video");
        await Task.Delay(30);
        Assert.DoesNotContain(g.Asked.ToArray(), a => a.StartsWith("seek"));
        g.Shows = "How to bake bread";
        Assert.Equal((Landed.There, S(605)), await goes);
        Assert.Equal(4, g.Asked.Count(a => a.StartsWith("seek 00:10:05 True")));
    }

    [Fact]
    public async Task WhatOnlyOpensItsPageWaitsForThatFilmAndNoOther()
    {
        var g = new FakeGuide { Shows = "Another film", Words = (true, Film) };
        Assert.Equal(Landed.Gone, (await Go(g, new(null, ["Wilson"]), Video with { Plays = false })).How);
        Assert.DoesNotContain(g.Asked, a => a.StartsWith("seek"));
    }

    [Fact]
    public async Task ItSaysWhyItCantGoThere()
    {
        var g = new FakeGuide { Shows = Video.Title, Words = (true, Film) };
        Assert.Equal(Landed.Lost, (await Go(g, new(null, ["submarine"]))).How);
        g = new() { Shows = Video.Title, Plays = new() { Moves = true }, Words = (false, Film) };
        Assert.Equal(Landed.Blind, (await Go(g, new(null, ["Wilson"]))).How);
        Assert.Equal((Landed.Near, S(100)), await Go(g, new(S(100), ["Wilson"]))); // The time alone does, and they hear that it is a guess.
        Assert.NotNull(Landing.Why(Landed.Near));
        Assert.Equal(Landed.Lost, (await Go(g, new(S(90 * 60), []))).How); // After its end.
        g = new() { Shows = Video.Title, Plays = new() { Moves = false }, Live = true };
        Assert.Equal(Landed.Fixed, (await Go(g, new(S(100), []))).How);
    }

    [Fact]
    public void AGuessBeginsWithItsChapter()
    {
        IReadOnlyList<(TimeSpan, string)> chapters = [(S(0), "Chapter 1"), (S(600), "Chapter 2"), (S(1200), "Chapter 3")];
        Assert.Equal(S(600), Landing.OfChapter(S(700), chapters, false));
        Assert.Equal(S(1000), Landing.OfChapter(S(1000), chapters, false)); // Too long before it.
        Assert.Equal(S(700), Landing.OfChapter(S(700), chapters, true)); // They said this time themselves.
        Assert.Null(Landing.OfChapter(null, chapters, false));
    }

    [Fact]
    public async Task NothingIsLookedForBeforeItHasBegun()
    {
        var g = new FakeGuide { Shows = Video.Title, Plays = new() { Moves = false } }; // Loading, or an ad.
        var goes = Go(g, new(null, ["Wilson"]));
        await Task.Delay(300);
        Assert.False(goes.IsCompleted);
        (g.Plays, g.Stands) = (new() { Moves = true }, true);
        await Task.Delay(200);
        Assert.False(goes.IsCompleted);
        (g.Words, g.Stands) = ((true, Film), false);
        Assert.Equal((Landed.There, S(605)), await goes);
    }

    [Fact]
    public async Task OpenTakesThePartAlong()
    {
        var g = new FakeGuide { Idle = true };
        g.Episodes[(5, 14)] = new("e1", PickKind.Episode, "Film 1") { Plays = true };
        var opened = new List<string>();
        var box = new Toolbox(g, () => default) { Act = (p, how, place) => { opened.Add($"{how} {p.Id} {place?.At} {string.Join(",", place?.Words ?? [])}"); return Task.FromResult<string?>(null); } };
        Shelf? shown = null;
        box.Shows += s => shown = s;
        async Task<Result> Run(string name, string input) => await box.Run(new("1", name, (JsonObject)JsonNode.Parse(input)!), default);
        var r = await Run("open", """{"find":"Film 1","kind":"film","how":"page","asked":true,"at":"1:02:03","scene":["wilson"," sorry "]}""");
        Assert.False(r.Wrong);
        Assert.Contains("Once it plays", r.Text); // It only has a page.
        await Run("open", """{"find":"Film 2","kind":"film","how":"play","asked":true}""");
        Assert.Equal(["play film:1 01:02:03 wilson,sorry", "play film:2  "], opened);
        await Run("show", """{"title":"Here","picks":[{"find":"Film 1","kind":"film","why":"x","scene":["wilson"]},{"find":"Film 2","kind":"film","why":"y"}]}""");
        Assert.Equal(["film:1"], shown!.Places!.Keys);
        g.Idle = false; // Something plays, and they didn't ask to leave it.
        await Run("open", """{"find":"Film 1","kind":"film","how":"play","asked":false,"at":"0:10"}""");
        Assert.Equal(S(10), shown!.Places!["film:1"].At);
        Assert.Equal(2, opened.Count);
    }

    [Fact]
    public async Task AnEpisodeIsFoundByItsNumber()
    {
        var g = new FakeGuide { Idle = true, Series = true };
        g.Episodes[(5, 14)] = new("e1", PickKind.Episode, "Film 1") { Plays = true };
        var opened = new List<string>();
        var box = new Toolbox(g, () => default) { Act = (p, _, _) => { opened.Add(p.Id); return Task.FromResult<string?>(null); } };
        foreach (var n in new[] { 14, 99 }) await box.Run(new("1", "open", (JsonObject)JsonNode.Parse($$"""{"find":"Film 1","kind":"series","season":5,"episode":{{n}},"how":"play","asked":true,"scene":["desert"]}""")!), default);
        Assert.Equal(["e1", "film:1"], opened); // Without that episode, the page of the series.
    }

    [Fact]
    public void ASentenceThatIsNotRememberedExactlyIsFoundByItsWords()
    {
        List<(TimeSpan, string)> film = [.. Film, (S(2000), "You shall never reach the lighthouse"), (S(2006), "before the lantern dies")];
        Assert.Equal(S(1995), Landing.Spot(film, [], new(null, ["we must reach that lighthouse by lantern"])));
        Assert.Null(Landing.Spot(film, [], new(null, ["the lighthouse on fire"]))); // One word is too little.
    }

    private static readonly AheadScript Script = new(true, [.. Film], [], S(6000));

    private static (Toolbox Box, FakeGuide Guide, List<Place?> Opened) Opens(bool screen, AheadScript? script)
    {
        var (g, opened) = (new FakeGuide { Idle = true, Reads = script }, new List<Place?>());
        return (new(g, () => new(false, screen)) { Act = (_, _, place) => { opened.Add(place); return Task.FromResult<string?>(null); } }, g, opened);
    }
    private static Task<Result> Open(Toolbox box, string more) => box.Run(new("1", Toolbox.Open, (JsonObject)JsonNode.Parse($$"""{"find":"Film 1","kind":"film","how":"play","asked":true,{{more}}}""")!), default);

    [Fact]
    public async Task ThePartIsFoundBeforeItOpens()
    {
        var (box, _, opened) = Opens(true, Script);
        Assert.Contains("0:10:05", (await Open(box, "\"scene\":[\"Wilson\"]")).Text);
        Assert.Equal(S(605), opened.Single()!.At);
        Assert.True(opened.Single()!.Sure);
    }

    [Fact]
    public async Task AFilmFromTheCatalogueStartsFromTheirLibrary()
    {
        var (g, opened) = (new FakeGuide { Idle = true, Reads = Script, Elsewhere = true }, new List<(string Id, string How, Place? Place)>());
        var box = new Toolbox(g, () => new(false, true)) { Act = (p, how, place) => { opened.Add((p.Id, how, place)); return Task.FromResult<string?>(null); } };
        Assert.Contains("It starts at 0:10:05", (await Open(box, "\"scene\":[\"Wilson\"]")).Text);
        Assert.Equal(("plex:1", "play", S(605)), (opened[0].Id, opened[0].How, opened[0].Place!.At));
        // The words don't fit, and then it gives up on the part: it plays all the same, and doesn't stop at the page.
        Assert.True((await Open(box, "\"scene\":[\"submarine\"]")).Wrong);
        await box.Run(new("2", Toolbox.Open, (JsonObject)JsonNode.Parse("""{"id":"plex:1","how":"page","asked":true}""")!), default);
        Assert.Equal(("plex:1", "play"), (opened[1].Id, opened[1].How));
    }

    [Fact]
    public async Task WhoeverAnswersReadsItOnceWhenTheWordsDontFit()
    {
        var (box, _, opened) = Opens(true, Script);
        var first = await Open(box, "\"scene\":[\"submarine\"]");
        Assert.True(first.Wrong);
        Assert.Contains("He was only a volleyball", first.Text);
        Assert.Empty(opened);
        await Open(box, "\"scene\":[\"submarine\"]"); // Not again.
        Assert.Equal(Landed.Lost, opened.Single()!.How);
        Assert.Null(opened.Single()!.At);
        await Open(box, "\"at\":\"0:25:00\"");
        Assert.Equal(S(1500), opened[1]!.At);
    }

    [Fact]
    public async Task NothingOfItIsSentWithoutTheirYes()
    {
        var (box, _, opened) = Opens(false, Script);
        Assert.DoesNotContain("volleyball", (await Open(box, "\"scene\":[\"submarine\"]")).Text);
        Assert.Equal(Landed.Lost, opened.Single()!.How);
    }

    [Fact]
    public async Task WhatCantBeReadAheadIsFoundOnceItPlays()
    {
        var (box, _, opened) = Opens(true, null);
        await Open(box, "\"scene\":[\"Wilson\"]");
        Assert.False(opened.Single()!.Sure);
    }

    [Fact]
    public async Task ItIsNotMovedWhenItBeganThere()
    {
        var g = new FakeGuide { Shows = Video.Title };
        Assert.Equal((Landed.There, S(300)), await Go(g, new(S(300), [])));
        Assert.DoesNotContain(g.Asked, a => a.StartsWith("seek"));
    }
}
