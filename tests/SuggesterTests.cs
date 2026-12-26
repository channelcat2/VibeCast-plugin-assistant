using VibeCast.Core;
using Xunit;

namespace VibeCast.Assist;

public class SuggesterTests
{
    [Fact]
    public void Lines_become_titles()
    {
        var all = Suggester.Read("Here you go:\n1. Paddington 2 | 2017 | film | Warm, funny and gently perfect.\n12 Angry Men | 1957 | film | One room, twelve tempers\n- **Dark** | 2017 | series | A village tangled in time\n| Heat | 1995 | film |\nNo year | soon | film | x\nnothing here");
        Assert.Equal([new("Paddington 2", 2017, false, "Warm, funny and gently perfect"), new("12 Angry Men", 1957, false, "One room, twelve tempers"), new("Dark", 2017, true, "A village tangled in time"), new("Heat", 1995, false, "")], all);
    }

    [Fact]
    public async Task It_asks_once_and_says_what_was_watched_only_when_given()
    {
        var mind = new FakeMind([new Said("Heat | 1995 | fi"), new Said("lm | Two professionals, one city")]);
        var all = await Suggester.Of(mind, Suggester.Ask(new("heist\nfilms", 24) { Series = false }, new(2026, 12, 26), []), default);
        Assert.Equal(new Suggestion("Heat", 1995, false, "Two professionals, one city"), Assert.Single(all));
        Assert.Equal(["It is 26 December 2026. Name 24 films for this: “heist films”"], mind.Heard);
        Assert.EndsWith("What they watched lately: Film 1; Film 2", Suggester.Ask(new("x", 5), new(2026, 12, 26), [FakeGuide.Film(1), FakeGuide.Film(2)]));
    }
}
