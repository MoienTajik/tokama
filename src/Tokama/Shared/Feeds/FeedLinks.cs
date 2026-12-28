using Tokama.Shared.Text;

namespace Tokama.Shared.Feeds;

internal static class FeedLinks
{
    /// <summary>An absolute http or https address with a usable host and no user info, or null. Relative text is resolved against <paramref name="baseUrl"/>.</summary>
    public static Uri? Web(string? text, Uri? baseUrl)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > 4096)
        {
            return null;
        }

        // A text that starts with "/" is never read as absolute: on Unix that gives a file: address, and the base is lost.
        if (trimmed.StartsWith('/') || !CanonicalUrl.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            if (baseUrl is null || !CanonicalUrl.TryCreate(baseUrl, trimmed, out uri))
            {
                return null;
            }
        }

        return Web(uri);
    }

    public static Uri? Web(Uri? uri) =>
        uri is not null && CanonicalUrl.CanWriteBack(uri) ? uri : null;
}
