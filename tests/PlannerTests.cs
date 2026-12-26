using VibeCast.Core;
using Xunit;

namespace VibeCast.Assist;

public class PlannerTests
{
    [Fact]
    public void AWishCanBeTakenBack()
    {
        Assert.True(Planner.Read("cancel | yes", Wish).TakenBack);
        Assert.False(Planner.Read("name | Cancel\nfilm | Heat | 1995 | One city", Wish).TakenBack);
    }

    private static readonly PlanWish Wish = new("old YouTube Poop videos", 30) { Games = ["Doom · DOS", "Myst · DOS", "Star Fox · Super Nintendo"] };

    [Fact]
    public void Lines_become_a_plan()
    {
        var plan = Planner.Read("name | YouTube Poop classics\nvideo | youtube poop the king 2007 | most viewed | medium\n- video | YTP Mama Luigi\nfilm | Heat | 1995 | One city\nseries | Dark | 2017 | A village\ngame | 3\ngame | 1, 9\nSure, here you go", Wish);
        Assert.Equal("YouTube Poop classics", plan.Name);
        Assert.Equal([new("youtube poop the king 2007") { Order = VideoOrder.MostSeen, Length = VideoLength.Medium }, new("YTP Mama Luigi")], plan.Searches);
        Assert.Equal([new("Heat", 1995, false, "One city"), new("Dark", 2017, true, "A village")], plan.Titles);
        Assert.Equal([2, 0], plan.Games);
    }

    [Fact]
    public void Only_what_can_be_won_comes()
    {
        var plan = Planner.Read("film | Heat | 1995 | x\nseries | Dark | 2017 | y\nvideo | cats\ngame | 1", new("x", 9) { Series = true, Videos = false });
        Assert.Equal("Dark", Assert.Single(plan.Titles).Title);
        Assert.Empty(plan.Searches);
        Assert.Empty(plan.Games);
    }

    [Fact]
    public void The_question_says_what_can_be_won()
    {
        var ask = Planner.Ask(Wish, new(2026, 12, 26), []);
        Assert.StartsWith("It is 26 December 2026. They want a pack of this: “old YouTube Poop videos”\nThis can be won: films, series, videos, games.", ask);
        Assert.EndsWith("\n3. Star Fox · Super Nintendo", ask);
    }

    [Fact]
    public void Numbers_of_videos_are_read()
    {
        Assert.Equal([2, 0], Planner.ReadCheck("3, 1, 3, 40", 5));
        Assert.Equal([], Planner.ReadCheck("0", 5));
        Assert.Null(Planner.ReadCheck("I can't tell from these titles", 5));
    }
}
