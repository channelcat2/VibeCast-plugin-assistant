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
        var g = new FakeGuide { Idle = true, Elsewhere = true };
        var opened = new List<string>();
        var box = new Toolbox(g, () => default) { Act = (p, how, place) => { opened.Add($"{how} {p.Id} {place?.At} {string.Join(",", place?.Words ?? [])}"); return Task.FromResult<string?>(null); } };
        Shelf? shown = null;
        box.Shows += s => shown = s;
        async Task<Result> Run(string name, string input) => await box.Run(new("1", name, (JsonObject)JsonNode.Parse(input)!), default);
        var r = await Run("open", """{"find":"Film 1","kind":"film","how":"page","asked":true,"at":"1:02:03","scene":["wilson"," sorry "]}""");
        Assert.False(r.Wrong);
        Assert.Contains("by itself", r.Text);
        await Run("open", """{"find":"Film 2","kind":"film","how":"play","asked":true}""");
        Assert.Equal(["play plex:1 01:02:03 wilson,sorry", "play plex:1  "], opened);
        await Run("show", """{"title":"Here","picks":[{"find":"Film 1","kind":"film","why":"x","scene":["wilson"]},{"find":"Film 2","kind":"film","why":"y"}]}""");
        Assert.Equal(["film:1"], shown!.Places!.Keys);
        g.Idle = false; // Something plays, and they didn't ask to leave it.
        await Run("open", """{"find":"Film 1","kind":"film","how":"play","asked":false,"at":"0:10"}""");
        Assert.Equal(S(10), shown!.Places!["plex:1"].At);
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
        Assert.Equal(["e1"], opened); // Without that episode nothing opens, for the page of the series is no scene.
    }

    private const string Wish = "show me the scene in Film 1 where the guy hits the wall and then the water goes all over him";
    private static (Toolbox Box, List<string> Opened, List<string> Said, List<Shelf> Shown) Asks(FakeGuide g, string asked)
    {
        var (opened, said, shown) = (new List<string>(), new List<string>(), new List<Shelf>());
        var box = new Toolbox(g, () => default) { Asked = () => asked, Act = (p, how, place) => { opened.Add($"{how} {p.Id} {place?.At}"); return Task.FromResult<string?>(null); } };
        box.Says += said.Add;
        box.Shows += shown.Add;
        return (box, opened, said, shown);
    }
    private static Task<Result> Call(Toolbox box, string tool, string input) => box.Run(new("1", tool, (JsonObject)JsonNode.Parse(input)!), default);

    [Theory, InlineData("""{"find":"Film 1","kind":"film","how":"page","asked":true}"""), InlineData("""{"find":"Film 1","kind":"film","how":"play","asked":true,"scene":["water"]}"""), InlineData("""{"find":"Film 1","kind":"film","how":"play","asked":false,"at":"1:00:00"}""")]
    public async Task APageIsNeverTheAnswerToAScene(string input)
    {
        var (box, opened, said, shown) = Asks(new FakeGuide { Idle = true }, Wish);
        for (var i = 0; i < 2; i++) Assert.True((await Call(box, "open", input)).Ends);
        Assert.Empty(opened);
        Assert.Contains("couldn't find “Film 1” (2001) in your Plex library", said[0]);
        Assert.Equal("film:1", shown[0].Picks.Single().Pick.Id);
    }

    [Fact]
    public async Task ASceneThatWasLeftOutIsAskedForOnceAndThenItPlays()
    {
        var g = new FakeGuide { Idle = false, Elsewhere = true, Reads = Script };
        var (box, opened, _, shown) = Asks(g, Wish);
        var first = await Call(box, "open", """{"find":"Film 1","kind":"film","how":"page","asked":false}""");
        Assert.True(first.Wrong);
        Assert.Contains("which part", first.Text);
        await Call(box, "open", """{"find":"Film 1","kind":"film","how":"page","asked":false,"scene":["Wilson"]}""");
        await Call(box, "open", """{"find":"Film 1","kind":"film","how":"page","asked":false}""");
        Assert.Equal(["play plex:1 00:10:05", "play plex:1 "], opened);
        Assert.Empty(shown);
        // Without such words a page is still a page.
        (box, opened, _, _) = Asks(new FakeGuide { Idle = true }, "tell me about Film 1");
        await Call(box, "open", """{"find":"Film 1","kind":"film","how":"page","asked":true}""");
        Assert.Equal(["page film:1 "], opened);
    }

    [Fact]
    public async Task ACardForASceneStartsAndASeriesNeedsItsEpisode()
    {
        var (box, _, _, shown) = Asks(new FakeGuide { Idle = true }, Wish);
        const string card = """{"title":"Here","picks":[{"find":"Film 1","kind":"film","why":"x"}]}""";
        Assert.True((await Call(box, "show", card)).Wrong);
        Assert.False((await Call(box, "show", card)).Wrong);
        Assert.True(shown.Single().Starts);
        var g = new FakeGuide { Idle = true, Series = true, Own = true };
        (box, var opened, var said, _) = Asks(g, "find me the gong scene in Film 1");
        Assert.Contains("season, episode", (await Call(box, "open", """{"find":"Film 1","kind":"series","how":"play","asked":true,"scene":["gong"]}""")).Text);
        Assert.True((await Call(box, "open", """{"find":"Film 1","kind":"series","season":1,"episode":99,"how":"play","asked":true,"scene":["gong"]}""")).Ends);
        Assert.Contains("that episode", said.Single());
        Assert.Empty(opened);
    }

    [Theory, InlineData(Wish, true), InlineData("find me the gong scene in Andor season 1 episode 2", true), InlineData("skip to the part where he falls", true), InlineData("play 1408", false), InlineData("show me films with a great fight scene", false), InlineData("who wrote that scene", false)]
    public void AWishForASceneIsKnown(string words, bool scene) => Assert.Equal(scene, Wording.IsScene(words));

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
        var (box, g, opened) = Opens(true, null);
        g.Elsewhere = true;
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

/// <summary>Scenes in which nobody says anything that tells of them.</summary>
public class QuietSceneTests
{
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);
    // Somebody strikes metal up in a tower, and much later somebody rings at a door.
    private static readonly List<(TimeSpan, string)> Quiet =
    [
        (S(160), "(CHATTERING CONTINUES)"), (S(238), "(METAL RINGING)"), (S(250), "(LOUD MELODIC CLANGING)"), (S(258), "(RHYTHMIC CLANGING ECHOING)"), (S(269), "(LOUD METALLIC CLANG)"), (S(300), "Good morning."),
        (S(500), "During the rebellion?"), (S(736), "(DOORBELL CHIMES)"), (S(740), "Coming!"), (S(1205), "(METAL CLANGING)"), (S(1208), "(METAL CLANGING IN DISTANCE)"), (S(1500), "What was that noise?"),
    ];

    [Theory, InlineData("bell", "(DOORBELL CHIMES)", false), InlineData("ring", "During the rebellion?", false), InlineData("bell", "(BELLS TOLLING)", true), InlineData("chime", "(DOORBELL CHIMES)", true), InlineData("clanging", "a loud clang", true),
        InlineData("metal", "METALLIC", true), InlineData("glass shatters", "(GLASS SHATTERING)", true), InlineData("bigger boat", "a bigger", false), InlineData("鐘の音", "遠くで鐘の音がする", true), InlineData("Glocke", "Die Glocken läuten", true), InlineData("run", "he's running", true)]
    public void ItGoesByWholeWords(string word, string line, bool there) => Assert.Equal(there, new Matching.Sought(word).In(Matching.Of(line), null));

    [Fact]
    public void ADoorbellIsNoBellTower()
    {
        Place gong = new(null, ["gong", "bell", "clanging", "metal ringing", "hammer"]);
        var fits = Landing.Rank(Quiet, [], gong);
        Assert.Equal(S(233), fits[0].At);
        Assert.Contains(fits, f => Math.Abs((f.At - S(1200)).TotalSeconds) < 1);
        // Two sounds are heard in more than one place, so it doesn't claim to know.
        Assert.False(Landing.Certain(fits, gong));
        Assert.True(Landing.Certain(Landing.Rank(Quiet, [], gong with { At = S(250) }), gong with { At = S(250) }));
    }

    [Fact]
    public void OneOfManyWordsIsNoProof()
    {
        Place p = new(null, ["gong", "tower", "hammer", "chime"]);
        Assert.Equal(S(731), Landing.Spot(Quiet, [], p));
        Assert.False(Landing.Certain(Landing.Rank(Quiet, [], p), p));
    }

    private static Task<Result> Run(Toolbox box, string tool, string input) => box.Run(new("1", tool, (JsonObject)JsonNode.Parse(input)!), default);

    [Fact]
    public async Task WhatIsNotCertainIsReadFirstAndThenSaidToBeAGuess()
    {
        var (g, opened) = (new FakeGuide { Idle = true, Reads = new(true, Quiet, [], S(2300)) }, new List<Place?>());
        var box = new Toolbox(g, () => new(false, true)) { Act = (_, _, place) => { opened.Add(place); return Task.FromResult<string?>(null); } };
        var first = await Run(box, Toolbox.Open, """{"find":"Film 1","kind":"film","how":"play","asked":true,"scene":["gong","tower","hammer","chime"]}""");
        Assert.True(first.Wrong);
        Assert.Empty(opened);
        Assert.Contains("0:12:11", first.Text);
        Assert.Contains("METALLIC CLANG", first.Text);
        Assert.Contains("[no words for 78 s]", first.Text);
        // The words it gives along don't take it elsewhere again.
        var second = await Run(box, Toolbox.Open, """{"find":"Film 1","kind":"film","how":"play","asked":true,"at":"0:03:50","scene":["chime"],"sure":false,"others":["0:20:00","0:03:50","x"]}""");
        Assert.Contains("aren't sure", second.Text);
        Assert.Equal((S(230), Landed.Unsure), (opened[0]!.At, opened[0]!.How));
        Assert.Equal([S(1200)], opened[0]!.Others);
    }

    [Fact]
    public async Task WithoutTheirYesItGoesToTheBestPlaceAndSaysThatItIsNotSure()
    {
        var (g, opened) = (new FakeGuide { Idle = true, Reads = new(true, Quiet, [], S(2300)) }, new List<Place?>());
        var box = new Toolbox(g, () => default) { Act = (_, _, place) => { opened.Add(place); return Task.FromResult<string?>(null); } };
        Assert.DoesNotContain("CLANG", (await Run(box, Toolbox.Open, """{"find":"Film 1","kind":"film","how":"play","asked":true,"at":"0:30:00","scene":["gong","bell","clanging","metal ringing","hammer"]}""")).Text);
        Assert.Equal((S(233), Landed.Unsure), (opened[0]!.At, opened[0]!.How));
        Assert.Equal([S(1800), S(1200)], opened[0]!.Others);
        Assert.NotNull(Landing.Why(Landed.Unsure));
    }

    [Fact]
    public async Task GoingThereTakesTheOtherPlacesAlong()
    {
        var (g, went) = (new FakeGuide { Words = (true, Quiet) }, new List<(Place, bool)>());
        var box = new Toolbox(g, () => new(false, true)) { Move = (p, scene) => { went.Add((p, scene)); return Task.FromResult<string?>(null); } };
        Assert.Contains("no words for", (await Run(box, Toolbox.Scenes, "{}")).Text);
        await Run(box, Toolbox.Go, """{"say":"Here.","at":"0:03:50","sure":false,"others":["0:20:00"]}""");
        await Run(box, Toolbox.Go, """{"say":"Back.","by_seconds":-10}""");
        Assert.Equal((Landed.Unsure, true, 1), (went[0].Item1.How, went[0].Item2, went[0].Item1.Others.Count));
        Assert.False(went[1].Item2);
    }

    [Theory, InlineData("show me the gong scene", true), InlineData("the gong scene in Andor", true), InlineData("Andor", false)]
    public void ASceneIsNoName(string heard, bool wish) => Assert.Equal(wish, Wording.IsWish(heard));

    [Theory, InlineData("Wrong scene.", true), InlineData("No, that's not it", true), InlineData("that's the wrong part", true), InlineData("next one", true), InlineData("Try another place", true), InlineData("not that one", true),
        InlineData("next episode", false), InlineData("the wrong trousers", false), InlineData("wrong scene, I meant the one with the boat", false)]
    public void TheySayThatItIsWrong(string heard, bool wrong) => Assert.Equal(wrong, Wording.IsElsewhere(heard));
}
