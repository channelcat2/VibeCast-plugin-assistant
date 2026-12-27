using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VibeCast.Assist;

/// <summary>Tells a wish or a question from the name of something, so that a plain search stays as quick as it is.</summary>
internal static partial class Wording
{
    [GeneratedRegex(@"^\s*(?:(?:hey|hi|ok|okay|ask|tell)\s+)?(?:claude|chat\s?gpt|gemini|grok|assistant|the assistant)\b[\s,:]*(?:to\s+)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Called();

    // How a wish begins. What follows may be anything.
    [GeneratedRegex(@"^(?:please\s+)?(?:take me|bring me|skip (?:to|ahead|back|forward|past|the|this|\d)|jump (?:to|ahead|back|forward)|go (?:to the|back to|back \w+ (?:seconds?|minutes?)|forward (?:to|\w+ (?:seconds?|minutes?)))|rewind (?:to|\w+ (?:seconds?|minutes?))|fast forward to|show me (?:the (?:scene|part|bit|moment)|when|where|how)|play the (?:scene|part|bit)|turn (?:on|off) (?:the )?(?:subtitles|captions)|(?:check|raise|increase|improve|change|set|fix) (?:the|this|it|my|to)|switch to|give me|find me|get me|download (?=\S)|upgrade (?=\S)|recommend|suggest|surprise me|help me|i want|i'd like|i would like|i feel|i'm|i am|i need|i'm in|we want|we'd like|we're|we are|let's|lets|set the mood|make it|play (?=\S)|put on (?=\S)|show me (?:some|something|a|an|what|the best)|find (?:some|something|a|an)|anything|something|some|"
        + @"what should|what can|what could|what do you|what would|what else|what is|what are|what's|whats|what was|what did|what does|what happened|what just|what happens|what has|what have|where do|where have|where did|who did|who just|whose|who has|catch me up|remind me|what movie|what film|what show|what game|which|who is|who's|who are|who was|who plays|who played|who directed|who made|where can|where is|where was|when did|when was|when does|when is|why|how long|how many|how much|how does|how did|how is|how are|how's|how far|how old|"
        + @"is there|is this|is it|is that|are there|do i|do you|does|did|can you|can i|can we|could you|would|should|have i|tell me|explain|best|good|more like|more of|similar)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Begins();

    // Words that no title needs, but a wish often has.
    [GeneratedRegex(@"\b(?:vibes?|mood|recommendations?|suggestions?|like this|to watch|to play|to listen to|for tonight|for the kids|for kids|with the kids|for a date|date night|movie night|game night|kind of|sort of|similar to|reminds me|in the background|cozy|cosy|chill|relaxing|the (?:scene|part|bit|moment) (?:where|when|with)|the (?:[\w\'-]+ ){1,4}scene|(?:video|picture|sound|better|higher|best|highest|this) quality|in 4k|(?:my|the) downloads|where i was|feel[- ]good|under (?:an|one|two|\d+) (?:hours?|minutes)|movies? (?:about|with|like|where|from|for)|films? (?:about|with|like|where|from|for)|shows? (?:about|with|like|where|from|for)|series (?:about|with|like|where|from|for)|games? (?:about|with|like|where|from|for))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Within();

    /// <summary>The words without the name of the one who is asked. Called says whether there was one.</summary>
    public static (string Words, bool Called) Plain(string heard)
    {
        var m = Called().Match(heard);
        var rest = heard[m.Length..].Trim();
        return m.Success && rest.Length > 0 ? (rest, true) : (heard.Trim(), false);
    }

    /// <param name="isTitle">Whether something is called exactly that, as <see cref="Bare"/> writes it. "What's Up, Doc?" is a film.</param>
    public static bool IsWish(string heard, Func<string, bool>? isTitle = null)
    {
        var (words, called) = Plain(heard);
        if (called) return true;
        var plain = words.Replace('’', '\'').TrimEnd('.', '!');
        var count = plain.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        if (count < 2) return false;
        if (!plain.EndsWith('?') && !Begins().IsMatch(plain) && !Within().IsMatch(plain) && !IsPopups(plain) && count < 9) return false;
        return isTitle?.Invoke(Bare(plain)) != true;
    }

    /// <summary>
    /// What to look up when somebody said only a name, such as "Inception" or "cats on YouTube", with the app when one was named. Null when it is more than that.
    /// </summary>
    public static (string Words, string? App)? Name(string heard, Func<string, bool>? isTitle = null)
    {
        var words = Plain(heard).Words;
        return !IsWish(words, isTitle) && VibeCast.Core.SpokenRequest.Read(words) is { Kind: VibeCast.Core.SpokenKind.Search, Words: { Length: > 1 } name } asked ? (name, asked.App) : null;
    }

    [GeneratedRegex(@"^(?:(?:yes|yeah|yep|sure|ok|okay)(?:\s+(?:please|do it|go ahead|start(?: (?:it|them|all))?|all of them))?|please do|do it|go ahead|start (?:it|them|them all|all|all of them)|(?:upgrade|download|get) (?:them|them all|all of them|it))(?:\s+please)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Agrees();
    /// <summary>A yes and nothing more. "Yes but not the last one" is something else.</summary>
    public static bool IsYes(string heard) => Agrees().IsMatch(string.Join(' ', heard.Split([' ', ',', '.', '!'], StringSplitOptions.RemoveEmptyEntries)));

    [GeneratedRegex(@"^(?:no\s+)?(?:(?:that's|thats|that is|that was|this is|it's|its|it is)\s+)?(?:the\s+)?(?:wrong (?:scene|part|place|spot|moment|bit)|not (?:it|the (?:right |correct )?(?:one|scene|part|place|spot|moment|bit))|not (?:this|that) (?:one|scene|part|place|spot|moment|bit)|(?:(?:try|show me|go to|play)\s+)?(?:the\s+)?(?:next|another|a different|the other|other) (?:one|scene|part|place|spot|moment|bit))$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Elsewhere();
    /// <summary>It went to the wrong scene, and they say nothing more than that.</summary>
    public static bool IsElsewhere(string heard) => Elsewhere().IsMatch(string.Join(' ', heard.Replace('’', '\'').Split([' ', ',', '.', '!', '?'], StringSplitOptions.RemoveEmptyEntries)));

    [GeneratedRegex(@"\b(?:the|that|this)\s+(?:[\w'-]+\s+){0,5}(?:scene|part|bit|moment)\b|\bscene\s+(?:where|when|in|of|from|with)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OfScene();
    [GeneratedRegex(@"\b(?:show|find|play|go|take|bring|skip|jump|put|open|start|watch|see|pull)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Wants();
    /// <summary>They want to see a scene, so a page or the beginning is not what they asked for.</summary>
    public static bool IsScene(string heard) => heard.Replace('’', '\'') is var plain && OfScene().IsMatch(plain) && Wants().IsMatch(plain);

    [GeneratedRegex(@"\b(?:drinking game|pop-?\s?ups?|bingo|tally|(?:facts?|trivia|jokes?)\b.*\b(?:while|during|as) (?:we|i|it|this)\b.*|(?:while|as) (?:we|i) watch|(?:keep )?count (?:how|every|each|the|all)|(?:make|turn) (?:this|it|that|\w[\w' ]{0,40}) (?:into )?a game)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OfPopups();
    /// <summary>They want something to appear while they watch, such as a drinking game.</summary>
    public static bool IsPopups(string heard) => OfPopups().IsMatch(heard.Replace('’', '\''));

    /// <summary>The words have this title in them, as words of its own.</summary>
    public static bool Names(string heard, string title)
    {
        static string Spaced(string s) => $" {string.Join(' ', new string([.. s.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && c is not ('\'' or '’')).Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries))} ";
        return Spaced(title) is { Length: > 2 } name && Spaced(heard).Contains(name, StringComparison.Ordinal);
    }

    public static string Bare(string title)
    {
        var s = new StringBuilder(title.Length);
        foreach (var c in title.Normalize(NormalizationForm.FormD)) if (char.IsLetterOrDigit(c)) s.Append(char.ToLowerInvariant(c));
        return s.ToString();
    }
}
