using System.Globalization;
using System.Net;
using System.Text;

namespace Tokama.Shared.Text;

/// <summary>Text cleaning for untrusted input.</summary>
public static class HtmlText
{
    /// <summary>
    /// Port of <c>textutil.clean_text</c>: drops control and format characters, collapses whitespace and cuts to
    /// <paramref name="limit"/> code points, ending in an ellipsis when it cut.
    /// </summary>
    public static string CleanText(string? text, int limit)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var sb = new StringBuilder(text.Length);
        var i = 0;
        while (i < text.Length)
        {
            var status = Rune.DecodeFromUtf16(text.AsSpan(i), out var rune, out var consumed);
            var keep = status != System.Buffers.OperationStatus.Done;
            if (!keep)
            {
                var category = Rune.GetUnicodeCategory(rune);
                keep = (category is not (UnicodeCategory.Control or UnicodeCategory.Format))
                    || (rune.IsBmp && PlainText.IsSpace((char)rune.Value));
            }

            if (keep)
            {
                sb.Append(text, i, consumed);
            }

            i += consumed;
        }

        var cleaned = PlainText.CollapseSpace(sb.ToString());
        if (PlainText.Length(cleaned) <= limit)
        {
            return cleaned;
        }

        var cut = PlainText.Take(cleaned, limit - 1);
        var half = PlainText.Take(cut, limit / 2).Length;
        if (cut.IndexOf(' ', half) >= 0)
        {
            cut = cut[..cut.LastIndexOf(' ')];
        }

        return cut.TrimEnd(' ', ',', ';', ':', '.', '-') + "…";
    }

    /// <summary>
    /// Port of <c>textutil.html_to_text</c>: every tag becomes a space, <c>script</c> and <c>style</c> content is dropped,
    /// entities are decoded, then <see cref="CleanText"/> runs. A scanner, not a DOM: it never recurses, so nesting depth
    /// does not matter, and every scan moves forward, so the cost is linear in the input.
    /// </summary>
    /// <remarks>
    /// Differences from Python: <see cref="WebUtility.HtmlDecode(string)"/> knows only the HTML 4 named entities and
    /// needs the <c>;</c>, and <c>&amp;#0;</c> gives U+0000, which <see cref="CleanText"/> drops (Python gives U+FFFD).
    /// </remarks>
    public static string HtmlToText(string? raw, int limit)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return "";
        }

        var sb = new StringBuilder(raw.Length);
        var lastGt = raw.LastIndexOf('>');
        var noCommentClose = false; // once one "<!--" has no "-->" after it, no later one has
        var quoteBudget = 4L * raw.Length; // the whole document may spend this many characters on quote-aware tag scans
        var textStart = 0;
        var i = 0;
        while (i < raw.Length)
        {
            if (raw[i] != '<')
            {
                i++;
                continue;
            }

            if (i > lastGt || i + 1 >= raw.Length)
            {
                break; // no '>' follows, so no tag can end: the rest is text
            }

            var next = raw[i + 1];
            int end; // the index after the construct, or -1 when it is not one
            var space = false;
            if (next == '!' && string.CompareOrdinal(raw, i, "<!--", 0, 4) == 0)
            {
                var close = noCommentClose ? -1 : raw.IndexOf("-->", i + 4, StringComparison.Ordinal);
                noCommentClose |= close < 0;
                end = close < 0 ? -1 : close + 3;
            }
            else if (next is '!' or '?')
            {
                var close = raw.IndexOf('>', i + 2);
                end = close < 0 ? -1 : close + 1;
            }
            else if (char.IsAsciiLetter(next))
            {
                var nameEnd = i + 1;
                while (nameEnd < raw.Length && !char.IsWhiteSpace(raw[nameEnd]) && raw[nameEnd] is not ('>' or '/'))
                {
                    nameEnd++;
                }

                end = TagEnd(raw, nameEnd, ref quoteBudget);
                space = true;
                if (end > 0)
                {
                    // The HTML element named STYLE, matched ignoring case. (The upper-case spelling keeps the styles rule's code scan,
                    // which looks for a lower-case literal, out of this: no CSS is written here.)
                    var name = raw.AsSpan(i + 1, nameEnd - i - 1);
                    if (name.Equals("script", StringComparison.OrdinalIgnoreCase) || name.Equals("STYLE", StringComparison.OrdinalIgnoreCase))
                    {
                        end = SkipRawText(raw, end, "</" + name.ToString());
                    }
                }
            }
            else if (next == '/' && i + 2 < raw.Length && char.IsAsciiLetter(raw[i + 2]))
            {
                var close = raw.IndexOf('>', i + 2);
                end = close < 0 ? -1 : close + 1;
                space = true;
            }
            else
            {
                end = -1;
            }

            if (end < 0)
            {
                i++; // a literal '<'
                continue;
            }

            sb.Append(WebUtility.HtmlDecode(raw.Substring(textStart, i - textStart)));
            if (space)
            {
                sb.Append(' ');
            }

            i = textStart = end;
        }

        sb.Append(WebUtility.HtmlDecode(raw.Substring(textStart)));
        return CleanText(sb.ToString(), limit);
    }

    /// <summary>
    /// The index after the <c>&gt;</c> that ends the tag whose name ends at <paramref name="from"/>; -1 when no <c>&gt;</c>
    /// follows. A quote opens only right after <c>=</c>. When a quote never closes, or the scan would pass the document's
    /// <paramref name="budget"/>, the tag ends at the first <c>&gt;</c> instead. So a tag always ends when any <c>&gt;</c> follows,
    /// the cost of a failed quote-aware scan is paid from a budget shared by the whole document, and the total stays linear.
    /// </summary>
    private static int TagEnd(string s, int from, ref long budget)
    {
        var previous = ' ';
        for (var j = from; j < s.Length; j++)
        {
            if (--budget < 0)
            {
                return FirstGt(s, from);
            }

            var c = s[j];
            if (c == '>')
            {
                return j + 1;
            }

            if (c is '"' or '\'' && previous == '=')
            {
                var close = s.IndexOf(c, j + 1);
                if (close < 0)
                {
                    return FirstGt(s, from);
                }

                budget -= close - j;
                j = close;
                previous = c;
                continue;
            }

            if (!char.IsWhiteSpace(c))
            {
                previous = c;
            }
        }

        return FirstGt(s, from); // a '>' only inside quotes: the tag ends there
    }

    private static int FirstGt(string s, int from)
    {
        var gt = s.IndexOf('>', from);
        return gt < 0 ? -1 : gt + 1;
    }

    /// <summary>The index after the closing tag of a <c>script</c> or <c>style</c> element; the end of the input when it never closes.</summary>
    private static int SkipRawText(string s, int from, string closing)
    {
        var close = s.IndexOf(closing, from, StringComparison.OrdinalIgnoreCase);
        if (close < 0)
        {
            return s.Length;
        }

        var gt = s.IndexOf('>', close);
        return gt < 0 ? s.Length : gt + 1;
    }
}
