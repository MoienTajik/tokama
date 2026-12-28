using System.Globalization;
using System.Text.RegularExpressions;

namespace Tokama.Features.Fetching;

internal static partial class CacheControl
{
    /// <summary>The <c>max-age</c> directive, or null. <c>s-maxage</c> is not it. Parsed by hand: only SafeHttp may use <c>System.Net.Http</c> types.</summary>
    public static TimeSpan? MaxAge(string? header)
    {
        if (header is null || MaxAgePattern().Match(header) is not { Success: true } match)
        {
            return null;
        }

        return TimeSpan.FromSeconds(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture));
    }

    [GeneratedRegex(@"(?:^|,)\s*max-age\s*=\s*""?(\d{1,9})""?\s*(?=,|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MaxAgePattern();
}
