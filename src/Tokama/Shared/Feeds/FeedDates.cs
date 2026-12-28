using System.Globalization;
using System.Text.RegularExpressions;

namespace Tokama.Shared.Feeds;

/// <summary>Feed dates are written in many ways. Anything that is not a date between 1970 and 9998 is "unknown".</summary>
public static partial class FeedDates
{
    private static readonly string[] _rfc822Formats =
    [
        "d MMM yyyy HH:mm:ss zzz",
        "d MMM yyyy HH:mm zzz",
        "d MMM yy HH:mm:ss zzz",
        "d MMMM yyyy HH:mm:ss zzz",
        "d MMM yyyy HH:mm:ss",
    ];

    private static readonly Dictionary<string, string> _zones = new(StringComparer.OrdinalIgnoreCase)
    {
        ["GMT"] = "+00:00",
        ["UT"] = "+00:00",
        ["UTC"] = "+00:00",
        ["Z"] = "+00:00",
        ["EST"] = "-05:00",
        ["EDT"] = "-04:00",
        ["CST"] = "-06:00",
        ["CDT"] = "-05:00",
        ["MST"] = "-07:00",
        ["MDT"] = "-06:00",
        ["PST"] = "-08:00",
        ["PDT"] = "-07:00",
    };

    /// <summary>The result is UTC. It is false for an empty string, text that is no date, and years before 1970 or after 9998.</summary>
    public static bool TryParse(string? text, out DateTimeOffset utc)
    {
        utc = default;
        var s = text?.Trim();
        if (string.IsNullOrEmpty(s) || s.Length > 100)
        {
            return false;
        }

        const DateTimeStyles styles = DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces;
        var culture = CultureInfo.InvariantCulture;
        DateTimeOffset value;
        bool ok;
        if (IsoStart().IsMatch(s))
        {
            ok = DateTimeOffset.TryParse(LongFraction().Replace(s, "$1"), culture, styles, out value);
        }
        else
        {
            var rfc = Rfc822(s);
            ok = DateTimeOffset.TryParseExact(rfc, _rfc822Formats, culture, styles, out value);
            if (!ok)
            {
                ok = DateTimeOffset.TryParse(s, culture, styles, out value);
            }
        }

        if (!ok)
        {
            return false;
        }

        value = value.ToUniversalTime();
        if (value.Year is < 1970 or > 9998)
        {
            return false;
        }

        utc = value;
        return true;
    }

    private static string Rfc822(string s)
    {
        s = Weekday().Replace(s, "");
        s = Spaces().Replace(s, " ").Trim();
        var zone = ZoneName().Match(s);
        if (zone.Success && _zones.TryGetValue(zone.Groups[1].Value, out var offset))
        {
            s = string.Concat(s.AsSpan(0, zone.Index), " ", offset);
        }
        else
        {
            s = NumericZone().Replace(s, "$1$2:$3");
        }

        return s;
    }

    [GeneratedRegex(@"^\d{4}-")]
    private static partial Regex IsoStart();

    [GeneratedRegex(@"(\.\d{7})\d+")]
    private static partial Regex LongFraction();

    [GeneratedRegex(@"^[A-Za-z]{3,9},\s*")]
    private static partial Regex Weekday();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\s+([A-Za-z]{1,3})$")]
    private static partial Regex ZoneName();

    [GeneratedRegex(@"([+-])(\d{2})(\d{2})$")]
    private static partial Regex NumericZone();
}
