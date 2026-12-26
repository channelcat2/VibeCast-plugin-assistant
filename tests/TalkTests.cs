using System.Text.Json.Nodes;
using Xunit;

namespace VibeCast.Assist;

public class TalkTests
{
    private static Wants Want(string name, string input = "{}") => new("1", name, (JsonObject)JsonNode.Parse(input)!);
    private readonly FakeGuide _guide = new();
    private Talk With(FakeMind mind) => new(mind, new Toolbox(_guide, () => default)) { Patience = TimeSpan.FromMilliseconds(200) };

    [Fact]
    public async Task ItLooksThingsUpAndThenAnswers()
    {
        var mind = new FakeMind([Want("find", """{"words":"a"}"""), Want("suggest")], [new Said("Here"), Want("show", """{"title":"T","picks":[{"id":"film:1","why":"w"}]}""")], [new Said("never asked for")]);
        var talk = With(mind);
        var (said, ended) = ("", new List<Trouble?>());
        talk.Says += t => said += t;
        talk.Ended += ended.Add;
        await talk.Ask("words", "around");
        Assert.Equal("Here", said); // Said and shown is the end, without another request.
        Assert.Equal("around\n\nwords", mind.Heard[0]);
        Assert.Equal(["find", "suggest", "show"], mind.Heard.Skip(1).Select(h => h.Split(':')[0]));
        Assert.Null(Assert.Single(ended));
        Assert.False(talk.Busy);
    }

    [Fact]
    public async Task TakenBackItEndsWithoutAWord()
    {
        var mind = new FakeMind([Want("never_mind")], [new Said("never asked for")]);
        var tools = new Toolbox(_guide, () => default);
        var (said, back, ended) = ("", 0, new List<Trouble?>());
        tools.TakenBack += () => back++;
        var talk = new Talk(mind, tools);
        talk.Says += t => said += t;
        talk.Ended += ended.Add;
        await talk.Ask("something funny, never mind", "");
        Assert.Equal(("", 1), (said, back));
        Assert.Null(Assert.Single(ended));
    }

    [Fact]
    public async Task StoppedItForgetsTheQuestion()
    {
        var mind = new FakeMind([new Said("Well")]) { Hangs = true };
        var talk = With(mind);
        var ended = 0;
        talk.Says += _ => talk.Stop();
        talk.Ended += t => { Assert.Null(t); ended++; };
        await talk.Ask("words", "");
        Assert.Equal(["words", "back"], mind.Heard);
        Assert.Equal(1, ended);
    }

    [Fact]
    public async Task ANewQuestionTakesTheOldOnesPlace()
    {
        var mind = new FakeMind([new Said("One")], [new Said("Two")]) { Hangs = true };
        var talk = With(mind);
        var ended = 0;
        Task? second = null;
        talk.Ended += _ => ended++;
        talk.Says += t => { if (t == "One") { mind.Hangs = true; second = talk.Ask("second", ""); } else talk.Stop(); };
        await talk.Ask("first", "");
        await second!;
        Assert.Equal(["first", "back", "second", "back"], mind.Heard);
        Assert.Equal(1, ended); // Only of the one that is on the page.
    }

    [Fact]
    public async Task WhatTakesTooLongIsLeftOut()
    {
        _guide.Hangs = new();
        var mind = new FakeMind([Want("find", """{"words":"a"}""")], [new Said("Without it")]);
        await With(mind).Ask("words", "");
        Assert.StartsWith("find: wrong This took too long", mind.Heard[1]);
    }

    [Fact]
    public async Task ItNeverGoesOnForEver()
    {
        var talk = With(new FakeMind([.. Enumerable.Range(0, 50).Select(_ => new Bit[] { Want("find", """{"words":"a"}""") })]));
        Trouble? trouble = null;
        talk.Ended += t => trouble = t;
        await talk.Ask("words", "");
        Assert.NotNull(trouble);
        Assert.Equal(12, _guide.Asked.Count);
    }

    [Fact]
    public async Task Words_that_come_with_a_row_are_said_once_and_end_the_answer()
    {
        var mind = new FakeMind([Want("find", """{"words":"a"}""")], [Want("show", """{"say":"Try this.","title":"T","picks":[{"id":"film:1","why":"w"}]}"""), Want("show", """{"say":"And again.","title":"U","picks":[{"id":"film:1","why":"w"}]}""")], [new Said("never asked for")]);
        var tools = new Toolbox(_guide, () => default);
        var talk = new Talk(mind, tools);
        var (said, shown) = ("", 0);
        talk.Says += t => said += t;
        tools.Shows += _ => shown++;
        await talk.Ask("x", "");
        Assert.Equal(("Try this.", 2), (said, shown));
        Assert.Contains("say of the first one", Briefing.Along);
    }

    [Fact]
    public async Task OneTurnIsEnoughForTitlesItKnows()
    {
        var mind = new FakeMind([new Said("Try Film 1."), Want("show", """{"title":"T","picks":[{"find":"Film 1","kind":"film","why":"w"},{"find":"Invented","why":"w"}]}""")], [new Said("never asked for")]);
        var talk = With(mind);
        await talk.Ask("words", "");
        Assert.Equal(1, talk.Turns);
        Assert.True(talk.Waited > 0);
    }

    [Fact]
    public async Task WhatItPraisedAndIsNotThereIsPutRight()
    {
        var mind = new FakeMind([new Said("Try Invented!"), Want("show", """{"title":"T","picks":[{"find":"Film 1","kind":"film","why":"w"},{"find":"Invented","why":"w"}]}""")], [new Said(" That one isn't here.")]);
        var talk = With(mind);
        var said = "";
        talk.Says += t => said += t;
        await talk.Ask("words", "");
        Assert.Equal("Try Invented! That one isn't here.", said);
    }
}
