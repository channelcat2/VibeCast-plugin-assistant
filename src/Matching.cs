using System.Text.RegularExpressions;

namespace VibeCast.Assist;

/// <summary>
/// Whether a word is in a line. It goes by whole words, for "bell" is not in a doorbell nor in a rebellion, and "ring" not in "during". How a word ends
/// does not matter: clang, clangs and clanging are the same.
/// </summary>
internal static partial class Matching
{
    [GeneratedRegex(@"[\p{L}\p{M}\p{N}'’]+", RegexOptions.CultureInvariant)] private static partial Regex Parts();
    // These write without spaces, so there are no words to go by.
    [GeneratedRegex(@"[\p{IsHiragana}\p{IsKatakana}\p{IsCJKUnifiedIdeographs}\p{IsThai}\p{IsHangulSyllables}]", RegexOptions.CultureInvariant)] private static partial Regex Spaceless();
    [GeneratedRegex(@"^[^\p{L}\p{N}(\[]*[(\[][^)\]]*[)\]]\W*$", RegexOptions.CultureInvariant)] private static partial Regex Heard();

    internal sealed record Line(string[] Stems, string Bare);
    internal static Line Of(string text) => new(Stems(text), Wording.Bare(text));

    /// <summary>The line describes a sound, as in "(BELL TOLLING)", and nobody says it.</summary>
    public static bool IsSound(string text) => Heard().IsMatch(text);

    private static string[] Stems(string text) => [.. Parts().Matches(text).Select(m => Stem(Wording.Bare(m.Value))).Where(s => s.Length > 0)];

    internal static string Stem(string w)
    {
        if (w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss", StringComparison.Ordinal)) w = w[..^1];
        if (w.Length > 5 && w.EndsWith("ing", StringComparison.Ordinal)) w = w[..^3];
        else if (w.Length > 4 && w.EndsWith("ed", StringComparison.Ordinal) && !w.EndsWith("eed", StringComparison.Ordinal)) w = w[..^2];
        if (w.Length > 3 && w.EndsWith('e')) w = w[..^1];
        if (w.Length > 3 && w[^1] == w[^2]) w = w[..^1];
        return w;
    }

    /// <summary>A word or a phrase that is looked for.</summary>
    internal sealed record Sought(string Text)
    {
        private readonly string _bare = Wording.Bare(Text);
        private readonly bool _spaceless = Spaceless().IsMatch(Text);
        private readonly string[] _stems = Stems(Text);
        public int Words => _spaceless ? _bare.Length : _stems.Length;

        /// <param name="next">What is said can go on in the next line. Null at the end.</param>
        public bool In(Line line, Line? next)
        {
            if (_bare.Length < 2) return false;
            // A whole sentence is found also where a word is torn between two lines.
            if (_spaceless || _stems.Length > 1 && _bare.Length >= 8) { if (Torn(line.Bare, next?.Bare)) return true; }
            for (var i = 0; i < line.Stems.Length; i++)
            {
                var k = 0;
                while (k < _stems.Length && (i + k < line.Stems.Length ? line.Stems[i + k] : next?.Stems.ElementAtOrDefault(i + k - line.Stems.Length)) is { } there && Fits(there, _stems[k])) k++;
                if (k == _stems.Length && k > 0) return true;
            }
            return false;
        }
        /// <summary>How often it is in this line alone, and once when it goes on in the next.</summary>
        public int Times(Line line, Line? next)
        {
            if (!In(line, next)) return 0;
            if (_spaceless || _stems.Length == 0) return 1;
            var n = 0;
            for (var i = 0; i + _stems.Length <= line.Stems.Length; i++)
                if (Enumerable.Range(0, _stems.Length).All(k => Fits(line.Stems[i + k], _stems[k]))) { n++; i += _stems.Length - 1; }
            return Math.Max(1, n);
        }
        private bool Torn(string a, string? b) => a.Contains(_bare, StringComparison.Ordinal) || b is not null && !b.Contains(_bare, StringComparison.Ordinal) && (a + b).Contains(_bare, StringComparison.Ordinal);
        /// <summary>Metal is in metallic too.</summary>
        private static bool Fits(string there, string stem) => there == stem || stem.Length >= 5 && there.Length - stem.Length is > 0 and <= 3 && there.StartsWith(stem, StringComparison.Ordinal);
    }
}
