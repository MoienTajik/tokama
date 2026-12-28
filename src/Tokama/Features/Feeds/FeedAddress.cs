using System.Text.RegularExpressions;
using Tokama.Shared.Text;

namespace Tokama.Features.Feeds;

internal enum FeedAddressError
{
    Empty,
    Refused,
}

/// <summary>
/// User input to a web address, or the reason it is not one. This keeps non-web schemes out; SafeHttp still checks
/// the address, its redirects and DNS on every request.
/// </summary>
internal static partial class FeedAddress
{
    public static (Uri? Url, FeedAddressError? Error) Parse(string? input)
    {
        var text = input?.Trim() ?? "";
        if (text.Length == 0)
        {
            return (null, FeedAddressError.Empty);
        }

        if (text.Length > FeedsLimits.MaxInputLength || text.Any(c => c < ' '))
        {
            return (null, FeedAddressError.Refused);
        }

        if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            // parsed as it is
        }
        else if (text.StartsWith("//", StringComparison.Ordinal))
        {
            text = "https:" + text;
        }
        else if (SchemePrefix().Match(text) is { Success: true } scheme && !scheme.Groups[1].Value.Contains('.', StringComparison.Ordinal)
            && !NameAndPort().IsMatch(text))
        {
            // javascript:, data:, file:, feed:, mailto:, C:\
            return (null, FeedAddressError.Refused);
        }
        else
        {
            text = "https://" + text;
        }

        return WebAddress.TryParse(text, out var url) && url.Host.Length > 0
            ? (url, null)
            : (null, FeedAddressError.Refused);
    }

    /// <summary>
    /// The address to use for a host on the own network: without a typed scheme it is <c>http</c>, as such a server
    /// seldom has a certificate. <paramref name="url"/> is what <see cref="Parse"/> made of <paramref name="input"/>.
    /// </summary>
    public static Uri AtHome(string input, Uri url)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = input.Trim();
        if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return url;
        }

        return Parse("http://" + text.TrimStart('/')).Url ?? url;
    }

    // A name without a dot and a port, as of a service on the own network: freshrss:8080.
    [GeneratedRegex(@"^[A-Za-z0-9\-]+:[0-9]{1,5}(/|$)")]
    private static partial Regex NameAndPort();

    [GeneratedRegex(@"^([A-Za-z][A-Za-z0-9+.\-]*):")]
    private static partial Regex SchemePrefix();
}
