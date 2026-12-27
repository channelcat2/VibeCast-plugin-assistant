using VibeCast.Core;
using Xunit;

namespace VibeCast.Assist;

public class WordingTests
{
    [Theory]
    [InlineData("give me a christmas vibe"), InlineData("something funny for tonight"), InlineData("what should we watch"), InlineData("who plays the detective in this"), InlineData("I'm in the mood for a western")]
    [InlineData("who is that"), InlineData("what did they just say"), InlineData("what happened so far"), InlineData("where do I know this actor from"), InlineData("recommend a game for two"), InlineData("hey Claude, inception"), InlineData("ask gemini for a quiet film"), InlineData("a film about a heist that goes wrong in the snow with twins")]
    [InlineData("skip to the part where they find the boat"), InlineData("take me back to where I was"), InlineData("show me the scene with the shark"), InlineData("check the quality"), InlineData("make the picture better quality"), InlineData("go back five minutes"), InlineData("turn on subtitles"), InlineData("is this 4k"), InlineData("how are my downloads"), InlineData("show my downloads"), InlineData("upgrade all the clint eastwood movies in plex to 4k"), InlineData("download the newest dune"), InlineData("play that film with the volleyball"), InlineData("put on rain sounds"), InlineData("jump to the storm")]
    public void AWishGoesToTheAssistant(string heard) => Assert.True(Wording.IsWish(heard));

    [Theory]
    [InlineData("inception"), InlineData("the long goodbye"), InlineData("breaking bad"), InlineData("cats"), InlineData("lord of the rings"), InlineData("christmas jazz")]
    public void ANameStaysASearch(string heard) => Assert.False(Wording.IsWish(heard));

    [Theory]
    [InlineData("what's up doc"), InlineData("What’s Up, Doc?"), InlineData("who's afraid of virginia woolf"), InlineData("what we do in the shadows"), InlineData("find me guilty")]
    public void ATitleThatSoundsLikeAQuestionStaysASearch(string heard)
    {
        var titles = Atlas.Shipped.Titles.Select(t => Wording.Bare(t.Name)).ToHashSet();
        Assert.False(Wording.IsWish(heard, titles.Contains));
    }

    [Theory]
    [InlineData("inception", "inception", null), InlineData("Cats on YouTube.", "Cats", "youtube"), InlineData("the office on Netflix", "the office", "netflix"), InlineData("what's up doc", "what's up doc", null)]
    [InlineData("what should I watch on Netflix", null, null), InlineData("upgrade all the Clint Eastwood movies in Plex", null, null), InlineData("something funny", null, null), InlineData("who is that", null, null)]
    public void OnlyANameIsLookedUpAtOnce(string heard, string? words, string? app) => Assert.Equal(words is null ? null : (words, app), Wording.Name(heard, t => t == "whatsupdoc"));

    [Theory]
    [InlineData("hey claude, something cozy", "something cozy", true), InlineData("Ask ChatGPT for a comedy", "for a comedy", true), InlineData("claude", "claude", false), InlineData("a comedy", "a comedy", false)]
    public void ItsNameIsLeftOut(string heard, string words, bool called) => Assert.Equal((words, called), Wording.Plain(heard));

    [Fact]
    public void SentencesAreReadAsSoonAsTheyAreComplete()
    {
        var s = new Sentences();
        Assert.Empty(s.Add("Try **Dr. Strangelove**"));
        Assert.Equal(["Try Dr. Strangelove, rated 8.4."], s.Add(", rated 8.4. It's"));
        Assert.Equal(["It's funny!"], s.Add(" funny! And"));
        Assert.Equal("And short.", s.Add(" short.").FirstOrDefault() ?? s.Rest());
        Assert.Null(s.Rest());
    }

    [Fact]
    public void TheIdeasFitTheDay()
    {
        Assert.Contains(Screens.Ideas.For(new(2026, 12, 24, 20, 0, 0)), i => i.Contains("christmas"));
        Assert.DoesNotContain(Screens.Ideas.For(new(2026, 7, 4, 9, 0, 0)), i => i.Contains("christmas"));
        for (var h = 0; h < 24; h++) Assert.Equal(6, Screens.Ideas.For(new(2026, 3, 3, h, 0, 0)).Count);
    }

    [Theory, InlineData("Yes", true), InlineData("yes, please.", true), InlineData("Do it!", true), InlineData("start them all", true), InlineData("upgrade them", true), InlineData("yes but not the last one", false), InlineData("yesterday", false), InlineData("no", false), InlineData("don't start them", false)]
    public void OnlyAPlainYesIsOne(string heard, bool yes) => Assert.Equal(yes, Wording.IsYes(heard));

    [Theory]
    [InlineData("make a drinking game for Shrek"), InlineData("show me facts while we watch"), InlineData("count how often he says ogre"), InlineData("keep a tally of the explosions"), InlineData("turn Shrek into a game"), InlineData("I want popups"), InlineData("a drinking game for Shrek"), InlineData("drinking game for lord of war")]
    public void SomethingToGoAlongIsKnown(string heard) => Assert.True(Wording.IsPopups(heard) && Wording.IsWish(heard));

    [Theory]
    [InlineData("play Shrek"), InlineData("a game with snow"), InlineData("who made this"), InlineData("what games do I have"), InlineData("the count of monte cristo")]
    public void AndNothingElseIs(string heard) => Assert.False(Wording.IsPopups(heard));

    [Theory]
    [InlineData("a drinking game for shrek please", "Shrek", true), InlineData("is lord of war any good", "Lord of War", true), InlineData("whats up doc trivia", "What's Up, Doc?", true), InlineData("shrekking", "Shrek", false), InlineData("anything", "", false)]
    public void ATitleInTheWordsIsKnown(string heard, string title, bool named) => Assert.Equal(named, Wording.Names(heard, title));
}
