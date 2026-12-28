using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Tokama.Shared.Feeds;

/// <summary>
/// Feeds without a DTD often use HTML named entities such as <c>&amp;nbsp;</c>, which XML does not define. This rewrites
/// each one that names one character to a numeric reference. The rewrite never expands anything: every replacement is
/// one character, nothing is fetched, and a DOCTYPE is still ignored by the reader.
/// </summary>
internal static partial class HtmlEntities
{
    private static readonly string[] _xmlNames = ["amp", "lt", "gt", "quot", "apos"];

    /// <summary>The bytes with named entities rewritten, or null when nothing changed.</summary>
    public static byte[]? ToNumeric(ReadOnlySpan<byte> body)
    {
        // Latin-1 maps every byte to itself, so this is exact for UTF-8 and any ASCII-compatible encoding.
        var text = Encoding.Latin1.GetString(body);
        var changed = false;
        var rewritten = Entity().Replace(text, match =>
        {
            if (_xmlNames.Contains(match.Groups[1].Value, StringComparer.Ordinal))
            {
                return match.Value;
            }

            var decoded = WebUtility.HtmlDecode(match.Value);
            if (decoded.Length == 1 && !string.Equals(decoded, match.Value, StringComparison.Ordinal))
            {
                changed = true;
                return "&#" + ((int)decoded[0]).ToString(System.Globalization.CultureInfo.InvariantCulture) + ";";
            }

            return match.Value;
        });
        return changed ? Encoding.Latin1.GetBytes(rewritten) : null;
    }

    [GeneratedRegex("&([A-Za-z][A-Za-z0-9]{1,30});", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Entity();
}
