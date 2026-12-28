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
        else if (SchemePrefix().Match(text) is { Success: true } scheme && !scheme.Groups[1].Value.Contains('.', StringComparison.Ordinal))
        {
            // javascript:, data:, file:, feed:, mailto:, localhost:8080, C:\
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

    [GeneratedRegex(@"^([A-Za-z][A-Za-z0-9+.\-]*):")]
    private static partial Regex SchemePrefix();
}
