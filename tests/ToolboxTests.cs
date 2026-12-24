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
        box.Act = (p, how) => { opened.Add($"{how} {p.Id}"); return Task.FromResult<string?>(null); };
        Assert.True((await box.Run(Want("open", """{"id":"film:1","how":"play"}"""), default)).Wrong);
        await box.Run(Want("find", """{"words":"film"}"""), default);
        Assert.False((await box.Run(Want("open", """{"id":"film:1","how":"play"}"""), default)).Wrong);
        Assert.Equal(["play film:1"], opened);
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
}
