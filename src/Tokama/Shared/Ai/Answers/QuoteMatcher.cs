using System.Text;

namespace Tokama.Shared.Ai.Answers;

internal static class QuoteMatcher
{
    /// <summary>
    /// True when the quote, without punctuation at its edges, appears as whole words in the title or in the summary.
    /// Each field is searched alone, so a quote stitched across the two does not count. Whole words means no word
    /// character (<see cref="TextNorm.IsWordRune"/>) directly before or after the quote. No regex is built.
    /// </summary>
    public static bool QuoteFound(string title, string summary, string quote)
    {
        var needle = TextNorm.EdgeTrim(quote);
        if (needle.Length == 0)
        {
            return false;
        }

        return FoundIn(TextNorm.Norm(title), needle) || FoundIn(TextNorm.Norm(summary), needle);
    }

    private static bool FoundIn(string field, string needle)
    {
        var start = 0;
        while (start <= field.Length - needle.Length)
        {
            var i = field.IndexOf(needle, start, StringComparison.Ordinal);
            if (i < 0)
            {
                return false;
            }

            var end = i + needle.Length;
            if (!WordBefore(field, i) && !WordAt(field, end))
            {
                return true;
            }

            start = i + 1;
        }

        return false;
    }

    internal static bool WordBefore(string s, int index)
    {
        if (index <= 0)
        {
            return false;
        }

        Rune.DecodeLastFromUtf16(s.AsSpan(0, index), out var rune, out _);
        return TextNorm.IsWordRune(rune);
    }

    internal static bool WordAt(string s, int index)
    {
        if (index >= s.Length)
        {
            return false;
        }

        Rune.DecodeFromUtf16(s.AsSpan(index), out var rune, out _);
        return TextNorm.IsWordRune(rune);
    }
}
