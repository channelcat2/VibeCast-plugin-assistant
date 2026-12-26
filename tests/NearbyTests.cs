using System.Text.Json.Nodes;
using Xunit;

namespace VibeCast.Assist;

public class NearbyTests
{
    private static Pick P(string id, PickKind kind, string title, string where, bool mine = false) => new(id, kind, title) { Where = where, Mine = mine };
    private static readonly Pick
        Own = P("own", PickKind.Film, "Inception", "Your Plex", true), OwnToo = P("own2", PickKind.Film, "Inception: The Making", "Your Plex", true), Netflix = P("netflix", PickKind.Film, "Inception", "Hulu, Netflix"),
        Other = P("other", PickKind.Film, "The 5 Tests", "HBO Max"), Clip = P("clip", PickKind.Video, "Inception", "YouTube"), Clip2 = P("clip2", PickKind.Video, "Dolby 5.1 test", "YouTube"), Game = P("game", PickKind.Game, "Inception", "Retro games", true);

    private static string Sorted(string words, string? app, params Pick[] found) => string.Join(' ', Nearby.Sort(found, words, app, 8).Select(p => p.Id));

    [Fact]
    public void TheOpenAppComesFirstUnlessTheNameIsOfSomethingElse()
    {
        Assert.Equal("clip2 clip other", Sorted("5.1 test", "YouTube", Other, Clip2, Clip));
        Assert.Equal("own clip game own2", Sorted("inception", "YouTube", OwnToo, Own, Game, Clip)); // The film of their library.
        Assert.Equal("clip netflix", Sorted("inception", "YouTube", Netflix, Clip)); // One they don't have is no reason to leave YouTube.
        Assert.Equal("netflix own game clip", Sorted("Inception", "Netflix", Clip, Own, Game, Netflix));
        Assert.Equal("game own netflix clip", Sorted("Inception", "Retro games", Own, Netflix, Clip, Game));
        Assert.Equal("own own2 clip", Sorted("Inception", "Plex", Clip, OwnToo, Own)[..13]);
        Assert.Equal("other clip2 own", Sorted("5.1 test", null, Other, Clip2, Own)); // As it was found.
        Assert.Equal("own", Sorted("inception", "Twitch", Clip, Netflix, Own, Game)); // Nothing of Twitch is among them.
    }

    [Fact]
    public void AnAppThatIsNamedWinsAndTheHomePageSaysNothing()
    {
        ScreenNow On(string app) => new(app, null, null, false, default, default);
        Assert.Equal("Netflix", Nearby.Of("netflix", On("YouTube")));
        Assert.Equal("Plex", Nearby.Of("plex", On("Home")));
        Assert.Equal("YouTube", Nearby.Of(null, On("YouTube")));
        Assert.Null(Nearby.Of(null, On("Home")));
        Assert.Null(Nearby.Of(null, On("Search")));
        Assert.Null(Nearby.Of(null, null));
        Assert.All(Nearby.Searches, s => Assert.NotNull(Nearby.Id(s)));
        Assert.Equal(Nearby.Searches.Length, Nearby.Searches.Select(Nearby.Id).Distinct().Count());
        Assert.Null(Nearby.Id("Retro games"));
    }

    [Fact]
    public async Task ItOpensTheSearchOfAnAppButEndsNothingUnasked()
    {
        var (guide, went) = (new FakeGuide { Idle = true }, new List<string>());
        var box = new Toolbox(guide, () => default) { Seek = (w, a) => { went.Add($"{a}: {w}"); return Task.FromResult<string?>(null); } };
        Task<Result> Run(string input) => box.Run(new("1", "search_app", (JsonObject)JsonNode.Parse(input)!), default);
        var fine = await Run("""{"app":"Twitch","words":" chess ","asked":false}""");
        Assert.True(fine is { Wrong: false, Ends: true });
        Assert.True((await Run("""{"app":"Settings","words":"chess","asked":true}""")).Wrong);
        Assert.True((await Run("""{"app":"Twitch","words":" ","asked":true}""")).Wrong);
        guide.Idle = false;
        Assert.True((await Run("""{"app":"Netflix","words":"space","asked":false}""")).Wrong);
        Assert.False((await Run("""{"app":"HBO Max","words":"space","asked":true}""")).Wrong);
        Assert.Equal(["twitch: chess", "max: space"], went);
    }
}
