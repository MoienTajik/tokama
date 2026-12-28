using Tokama.Shared.Text;

namespace Tokama.Shared.Feeds;

/// <summary>The name a feed is shown with. Plain text: the page encodes it.</summary>
public static class FeedTitle
{
    // A feed address can be 2048 characters. A longer name keeps its start (which site) and its end (which feed).
    private const int _nameMax = 80;
    private const int _nameHead = 48;
    private const int _nameTail = 28;

    public static string Display(string? title, string? siteUrl, string url)
    {
        if (!string.IsNullOrWhiteSpace(title))
        {
            return title;
        }

        return WebAddress.TryParse(siteUrl, out var site) ? site.Host
            : WebAddress.TryParse(url, out var feed) ? AddressName(feed)
            : url;
    }

    // The address without its scheme, for a feed with no title and no site.
    private static string AddressName(Uri feed)
    {
        var name = feed.PathAndQuery == "/" ? feed.Host : feed.Host + feed.PathAndQuery;
        return name.Length > _nameMax
            ? string.Concat(name.AsSpan(0, _nameHead), "…", name.AsSpan(name.Length - _nameTail))
            : name;
    }
}
