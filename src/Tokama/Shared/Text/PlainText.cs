using System.Text;

namespace Tokama.Shared.Text;

/// <summary>
/// String helpers for the validator: one rule for what counts as space, and lengths that do not depend on UTF-16.
/// "Characters" means Unicode code points. A cut never splits a surrogate pair, and a broken surrogate unit counts
/// as one character and is kept as it is.
/// </summary>
public static class PlainText
{
    /// <summary>.NET whitespace plus the separators U+001C to U+001F.</summary>
    public static bool IsSpace(char c) => char.IsWhiteSpace(c) || (c >= '\u001C' && c <= '\u001F');

    /// <summary>Removes <see cref="IsSpace"/> characters from both ends.</summary>
    public static string Trim(string s)
    {
        var start = 0;
        var end = s.Length;
        while (start < end && IsSpace(s[start]))
        {
            start++;
        }

        while (end > start && IsSpace(s[end - 1]))
        {
            end--;
        }

        return s[start..end];
    }

    /// <summary>Every run of space becomes one blank, and none is left at either end.</summary>
    public static string CollapseSpace(string s)
    {
        var sb = new StringBuilder(s.Length);
        var pendingSpace = false;
        foreach (var c in s)
        {
            if (IsSpace(c))
            {
                pendingSpace = sb.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                sb.Append(' ');
                pendingSpace = false;
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    /// <summary>Length in code points.</summary>
    public static int Length(string s)
    {
        var count = 0;
        var i = 0;
        while (i < s.Length)
        {
            Rune.DecodeFromUtf16(s.AsSpan(i), out _, out var consumed);
            i += consumed;
            count++;
        }

        return count;
    }

    /// <summary>The first <paramref name="count"/> code points, never splitting a surrogate pair.</summary>
    public static string Take(string s, int count)
    {
        var i = 0;
        var taken = 0;
        while (i < s.Length && taken < count)
        {
            Rune.DecodeFromUtf16(s.AsSpan(i), out _, out var consumed);
            i += consumed;
            taken++;
        }

        return i >= s.Length ? s : s[..i];
    }
}
