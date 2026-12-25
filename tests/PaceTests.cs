using Xunit;

namespace VibeCast.Assist;

public class PaceTests
{
    [Theory]
    [InlineData("claude", "claude-haiku-5-5 low", "claude-opus-5-6 low", "claude-opus-5-6 medium")]
    [InlineData("chatgpt", "gpt-6-luna low", "gpt-6.1-terra low", "gpt-6.2-sol medium")]
    [InlineData("gemini", "gemini-helium minimal", "gemini-helium low", "gemini-4-neon medium")]
    [InlineData("grok", "grok-4.3 none", "grok-4.3 low", "grok-4.7 medium")]
    public void EachServiceHasOneForEachPace(string id, string fast, string balanced, string smart)
    {
        var s = new AssistantSettings();
        var service = Service.Of(id)!;
        string Now(Pace p) { s.Pace = p; var m = s.Model(service); return $"{m} {Paces.Effort(m, p)}"; }
        Assert.Equal([fast, balanced, smart], [Now(Pace.Fast), Now(Pace.Balanced), Now(Pace.Smart)]);
        s.Models[id] = "their-own";
        Assert.Equal("their-own medium", Now(Pace.Smart));
        Assert.Equal("their-own low", Now(Pace.Fast));
    }

    [Fact]
    public void APlanGivesWhatItHas()
    {
        var plan = Service.Of("chatgpt-plan")!;
        var s = new AssistantSettings();
        (string, string)[] all = [("gpt-6.3-astra", ""), ("gpt-6.2-sol", ""), ("gpt-6.1-terra", ""), ("gpt-6-luna", "")];
        Assert.Equal("gpt-6.1-terra", s.Model(plan, all)); // Not the first, which is the slowest here.
        Assert.Equal("gpt-7-new", s.Model(plan, [("gpt-7-new", "")]));
        Assert.Equal("", s.Model(plan, []));
        s.Pace = Pace.Fast;
        Assert.Equal("gpt-6.1-terra", s.Model(plan, all[..3]));
        s.Pace = Pace.Smart;
        Assert.Equal("gpt-6.3-astra", s.Model(plan, [all[2], all[0]]));
    }

    [Fact]
    public void TheVoiceBeginsBeforeTheFirstSentenceIsOver()
    {
        var s = new Sentences();
        Assert.Empty(s.Add("Sure, that one is Cast Away"));
        Assert.Equal(["Sure, that one is Cast Away,"], s.Add(", with Tom Hanks, from 2000"));
        Assert.Empty(s.Add(", and it is quite long, really"));
        Assert.Equal(["with Tom Hanks, from 2000, and it is quite long, really."], s.Add(". "));
        Assert.Equal(["It made 1,000,000 dollars in all."], new Sentences().Add("It made 1,000,000 dollars in all. "));
    }
}
