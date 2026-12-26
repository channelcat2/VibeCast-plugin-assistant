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
    public void Parts_of_a_wish_become_groups()
    {
        var plan = Planner.Read("name | Trash and treasure\ngroup | Terrible videos | 90% | common | uncommon\nvideo | worst music video ever | best | any\nfilm | The Room | 2003 | so bad\ngame | 2\ngroup | Acclaimed shorts | 10 | Epic | Legendary\nvideo | oscar winning short film | best | any\nfilm | Heat | 1995 | x\ngame | 1", Wish);
        Assert.Equal([new("Terrible videos", 0.9) { From = 0, To = 1 }, new("Acclaimed shorts", 0.1) { From = 3, To = 4 }], plan.Groups);
        Assert.Equal([0, 1], plan.Titles.Select(s => s.Group));
        Assert.Equal([1, 0], plan.Games);
        Assert.Equal([0, 1], plan.GameGroups);
        Assert.Equal(2, plan.Searches.Count);
    }

    private static readonly JudgeWish Found = new("90% terrible videos and 10% acclaimed shorts", ["Color TV static white noise 10 hours", "Friday - Rebecca Black", "The Phone Call, short film", "Vacuum review", "My cat"]) { Groups = [new("Terrible videos", 0.9) { To = 1 }, new("Acclaimed shorts", 0.1) { From = 3 }] };

    [Fact]
    public void What_was_found_is_judged()
    {
        Assert.Contains("\n2. Acclaimed shorts, 10%, epic to legendary\nWhat was found:\n1. Color TV static", Planner.Ask(Found));
        Assert.Equal([new(1, 0, "Everybody still sings it"), new(3, 0), new(2, 1, "Won an Oscar in 2015")], Planner.ReadJudged("group | 1 | 2, 4, 2, 99\ngroup | 2 | 3\ngreat | 3 | Won an Oscar in 2015.\ngreat | 2 | Everybody still sings it\ngreat | 1 | not among them", Found));
        Assert.Empty(Planner.ReadJudged("group | 1 |\ngroup | 2 |", Found)!);
        Assert.Null(Planner.ReadJudged("I can't tell from these titles", Found));
        Assert.Equal([new(4, 0)], Planner.ReadJudged("group | 1 | 5", Found with { Groups = [] }));
    }
}
