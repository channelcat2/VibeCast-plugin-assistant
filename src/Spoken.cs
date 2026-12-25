using System.Text;

namespace VibeCast.Assist;

/// <summary>Cuts an answer that comes in pieces into sentences that can be read aloud, each as soon as it is complete.</summary>
internal sealed class Sentences
{
    private readonly StringBuilder _rest = new();
    /// <summary>The first sentence may be cut at a comma after this many letters, so that the voice begins sooner.</summary>
    private const int Enough = 24;
    private bool _begun;

    public IEnumerable<string> Add(string piece)
    {
        _rest.Append(piece);
        var all = new List<string>();
        while (End() is var end and > 0)
        {
            if (Clean(_rest.ToString(0, end)) is { Length: > 0 } s) all.Add(s);
            _rest.Remove(0, end);
            _begun = true;
        }
        return all;
    }

    public string? Rest()
    {
        var s = Clean(_rest.ToString());
        _rest.Clear();
        return s.Length > 0 ? s : null;
    }

    private int End()
    {
        // Only once something follows, so that "7.5" and "Dr. No" are not torn apart more than they must be.
        for (var i = 0; i < _rest.Length - 1; i++)
        {
            if (_rest[i] == '\n') return i + 1;
            if (!_begun && i >= Enough && _rest[i] is ',' or ';' or ':' && char.IsWhiteSpace(_rest[i + 1])) return i + 1;
            if (_rest[i] is not ('.' or '!' or '?' or '…' or '。' or '！' or '？')) continue;
            if (_rest[i] is '。' or '！' or '？') return i + 1;
            var after = i + 1;
            while (after < _rest.Length && _rest[after] is '"' or '”' or '’' or ')' or '*') after++;
            if (after >= _rest.Length || !char.IsWhiteSpace(_rest[after])) continue;
            var word = i;
            while (word > 0 && char.IsLetter(_rest[word - 1])) word--;
            if (_rest[i] == '.' && _rest.ToString(word, i - word) is "Dr" or "Mr" or "Mrs" or "Ms" or "St" or "vs" or "Vol" or "No" or { Length: 1 }) continue;
            return after;
        }
        return 0;
    }

    /// <summary>Without the marks that are only for the eye.</summary>
    public static string Clean(string s) => s.Replace("**", "").Replace("*", "").Replace("`", "").Replace("#", "").Replace("—", ", ").Trim();
}
