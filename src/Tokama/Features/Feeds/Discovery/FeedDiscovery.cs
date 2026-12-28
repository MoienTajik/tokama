using Tokama.Shared.SafeHttp;

namespace Tokama.Features.Feeds.Discovery;

/// <summary>
/// Finds the feed behind an address the user typed: the address itself, the feeds its page links to, or a few
/// well-known paths. Every request goes through <see cref="SafeHttpClient"/>, and one call makes at most
/// <see cref="FeedsLimits.MaxRequestsPerAdd"/> of them. Takes an address and returns a result, so a catalog can wrap it.
/// </summary>
public sealed class FeedDiscovery(SafeHttpClient http)
{
    private static readonly SafeRequestOptions _options = new()
    {
        Accept = FeedsLimits.Accept,
        Timeout = FeedsLimits.RequestTimeout,
        MaxBodyBytes = FeedsLimits.MaxBodyBytes,
    };

    public async Task<DiscoveryResult> DiscoverAsync(Uri url, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(url);

        var page = await http.GetAsync(url, _options, ct).ConfigureAwait(false);
        var requests = 1;
        if (page.Error is SafeHttpError.TooLarge)
        {
            return new DiscoveryResult { Kind = DiscoveryKind.TooLarge, Requests = requests };
        }

        if (Failure(page, requests) is { } failed)
        {
            return failed;
        }

        var sniffed = FeedSniffer.Sniff(page.Body, page.FinalUrl);
        if (sniffed.IsFeed)
        {
            return Found(url, sniffed, requests);
        }

        // Not a feed: read it as a page.
        var candidates = HtmlFeedLinks.Find(page.Body, page.FinalUrl);
        if (candidates.Count > 1)
        {
            return new DiscoveryResult
            {
                Kind = DiscoveryKind.Several,
                Requests = requests,
                Host = page.FinalUrl.Host,
                Candidates = candidates,
            };
        }

        if (candidates.Count == 1)
        {
            var linked = candidates[0].Url;
            var response = await http.GetAsync(linked, _options, ct).ConfigureAwait(false);
            requests++;
            if (response.Error is SafeHttpError.Blocked or SafeHttpError.InvalidUrl)
            {
                return new DiscoveryResult { Kind = DiscoveryKind.Refused, Requests = requests };
            }

            var linkedFeed = response.IsSuccess ? FeedSniffer.Sniff(response.Body, response.FinalUrl) : SniffResult.NotAFeed;
            return linkedFeed.IsFeed
                ? Found(linked, linkedFeed, requests)
                : new DiscoveryResult { Kind = DiscoveryKind.NotFound, Requests = requests };
        }

        var origin = page.FinalUrl.GetLeftPart(UriPartial.Authority);
        foreach (var path in FeedsLimits.WellKnownPaths)
        {
            if (requests >= FeedsLimits.MaxRequestsPerAdd)
            {
                break;
            }

            var guess = new Uri(origin + path);
            var response = await http.GetAsync(guess, _options, ct).ConfigureAwait(false);
            requests++;
            if (!response.IsSuccess)
            {
                continue;
            }

            var guessed = FeedSniffer.Sniff(response.Body, response.FinalUrl);
            if (guessed.IsFeed)
            {
                return Found(guess, guessed, requests);
            }
        }

        return new DiscoveryResult { Kind = DiscoveryKind.NotFound, Requests = requests };
    }

    /// <summary>One request, and the body must be a feed. No page discovery: the address came from a list this slice built.</summary>
    public async Task<DiscoveryResult> FetchFeedAsync(Uri url, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(url);

        var response = await http.GetAsync(url, _options, ct).ConfigureAwait(false);
        if (Failure(response, 1) is { } failed)
        {
            return failed;
        }

        var sniffed = FeedSniffer.Sniff(response.Body, response.FinalUrl);
        return sniffed.IsFeed ? Found(url, sniffed, 1) : new DiscoveryResult { Kind = DiscoveryKind.NotFound, Requests = 1 };
    }

    // The first request of an add: a refused address, an unreachable site, or any other failure.
    private static DiscoveryResult? Failure(SafeResponse response, int requests)
    {
        var kind = response.Error switch
        {
            SafeHttpError.Blocked or SafeHttpError.InvalidUrl => DiscoveryKind.Refused,
            SafeHttpError.Timeout or SafeHttpError.Network => DiscoveryKind.Unreachable,
            not null => DiscoveryKind.NotFound,
            null when !response.IsSuccess => DiscoveryKind.NotFound,
            _ => (DiscoveryKind?)null,
        };
        return kind is { } k ? new DiscoveryResult { Kind = k, Requests = requests } : null;
    }

    private static DiscoveryResult Found(Uri requested, SniffResult sniffed, int requests) => new()
    {
        Kind = DiscoveryKind.Found,
        Requests = requests,
        Feed = new FoundFeed(requested, sniffed.Title, sniffed.SiteUrl),
    };
}
