using System.Text;
using Tokama.Shared.Text;

namespace Tokama.Shared.Ai.Answers;

/// <summary>Text normalisation for matching, for finding a quote in an item's text.</summary>
internal static class TextNorm
{
    private static readonly char[] _edgeChars = [' ', '.', ',', ';', ':', '!', '?', '"', '\'', '(', ')', '[', ']'];

    /// <summary>Python's <c>\w</c>: letters, numbers and underscore. Not .NET's <c>\w</c>, which also matches combining marks.</summary>
    public static bool IsWordRune(Rune r) => Rune.IsLetter(r) || Rune.IsNumber(r) || r.Value == '_';

    /// <summary>Python's <c>isalnum</c>.</summary>
    public static bool IsAlnumRune(Rune r) => Rune.IsLetter(r) || Rune.IsNumber(r);

    /// <summary>
    /// The number of whitespace-separated tokens that contain at least one letter or number. A token made only of
    /// symbols ("*", "|", "-", "&amp;", "_") is not a word.
    /// </summary>
    public static int RealWordCount(string s)
    {
        var count = 0;
        var counted = false; // the current token is already counted
        foreach (var rune in s.EnumerateRunes())
        {
            if (rune.IsBmp && PlainText.IsSpace((char)rune.Value))
            {
                counted = false;
            }
            else if (!counted && IsAlnumRune(rune))
            {
                counted = true;
                count++;
            }
        }

        return count;
    }

    public const int MinQuoteWords = 4;

    /// <summary>At least 4 words, and at least one letter: a quote made only of numbers is not evidence.</summary>
    public static bool IsEvidenceText(string s) => RealWordCount(s) >= MinQuoteWords && HasLetter(s);

    public static bool HasLetter(string s)
    {
        foreach (var rune in s.EnumerateRunes())
        {
            if (Rune.IsLetter(rune))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Approximates Python's <c>casefold</c>: lower-casing plus the common special foldings. Other full foldings
    /// (Armenian ligatures, Greek with iota subscript, Cherokee) are not ported. Quote and source go through the same
    /// function, so a quote copied exactly still matches.
    /// </summary>
    public static string CaseFold(string s)
    {
        var lower = s.ToLowerInvariant();
        if (!lower.Any(c => c >= '\u0080'))
        {
            return lower;
        }

        var sb = new StringBuilder(lower.Length);
        foreach (var c in lower)
        {
            switch (c)
            {
                case 'ß': sb.Append("ss"); break;
                case 'ς': sb.Append('σ'); break;
                case 'İ': sb.Append("i\u0307"); break;
                case 'ﬀ': sb.Append("ff"); break;
                case 'ﬁ': sb.Append("fi"); break;
                case 'ﬂ': sb.Append("fl"); break;
                case 'ﬃ': sb.Append("ffi"); break;
                case 'ﬄ': sb.Append("ffl"); break;
                case 'ﬅ':
                case 'ﬆ': sb.Append("st"); break;
                default: sb.Append(c); break;
            }
        }

        return sb.ToString();
    }

    public static string Norm(string s)
    {
        var folded = CaseFold(s)
            .Replace('’', '\'')
            .Replace('‘', '\'')
            .Replace('“', '"')
            .Replace('”', '"')
            .Replace('–', '-')
            .Replace('—', '-');
        return PlainText.CollapseSpace(folded);
    }

    public static string EdgeTrim(string s) => Norm(s).Trim(_edgeChars);
}
