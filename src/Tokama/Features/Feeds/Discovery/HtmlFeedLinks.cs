using Tokama.Shared.Text;

namespace Tokama.Features.Feeds.Discovery;

/// <summary>The feeds an HTML page advertises with <c>&lt;link rel="alternate"&gt;</c>.</summary>
internal static class HtmlFeedLinks
{
    /// <summary>What is read of a page. Feed links are near the start; YouTube's come after more than 800 KB.</summary>
    public const int MaxParsedBytes = 2 * 1024 * 1024;

    private static readonly string[] _feedTypes = ["application/rss+xml", "application/atom+xml", "application/feed+json"];

    /// <param name="html">The page body.</param>
    /// <param name="pageUrl">The address the page was finally served from.</param>
    public static IReadOnlyList<FeedCandidate> Find(ReadOnlyMemory<byte> html, Uri pageUrl)
    {
        var page = HtmlLinks.Read(html, pageUrl, MaxParsedBytes, link => link.HasRel("alternate") && IsFeedType(link.Type));

        var found = new List<FeedCandidate>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var link in page.Links)
        {
            if (!page.TryResolve(link.Href, out var url))
            {
                continue;
            }

            if (!seen.Add(CanonicalUrl.ForFeed(url)))
            {
                continue;
            }

            var title = HtmlText.CleanText(link.Title, FeedsLimits.CandidateTitleMax);
            found.Add(new FeedCandidate(url, title.Length == 0 ? null : title));
            if (found.Count == FeedsLimits.MaxCandidates)
            {
                break;
            }
        }

        return found;
    }

    private static bool IsFeedType(string? type)
    {
        if (type is null)
        {
            return false;
        }

        var semicolon = type.IndexOf(';', StringComparison.Ordinal);
        var essence = (semicolon >= 0 ? type[..semicolon] : type).Trim();
        return _feedTypes.Contains(essence, StringComparer.OrdinalIgnoreCase);
    }
}
