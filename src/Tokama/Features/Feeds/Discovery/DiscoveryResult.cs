namespace Tokama.Features.Feeds.Discovery;

public enum DiscoveryKind
{
    /// <summary>One feed was found and read. See <see cref="DiscoveryResult.Feed"/>.</summary>
    Found,

    /// <summary>The page advertises several feeds. See <see cref="DiscoveryResult.Candidates"/>.</summary>
    Several,

    /// <summary>The site answered, and there is no feed to be found.</summary>
    NotFound,

    /// <summary>The address is not one Tokama may fetch (SafeHttp refused it, or it is not a web address).</summary>
    Refused,

    /// <summary>The first request to the site timed out or failed on the network.</summary>
    Unreachable,

    /// <summary>The first request sent more than <see cref="FeedsLimits.MaxBodyBytes"/>. A later one that did is <see cref="NotFound"/>.</summary>
    TooLarge,
}

/// <summary>A feed that was fetched and sniffed. <see cref="Url"/> is the address that was requested, not the one after redirects.</summary>
public sealed record FoundFeed(Uri Url, string? Title, string? SiteUrl);

/// <summary>A feed a page links to. <see cref="Title"/> comes from the page: it is shown to the reader and never stored.</summary>
public sealed record FeedCandidate(Uri Url, string? Title);

public sealed record DiscoveryResult
{
    public required DiscoveryKind Kind { get; init; }

    /// <summary>How many requests were made.</summary>
    public int Requests { get; init; }

    public FoundFeed? Feed { get; init; }

    /// <summary>The site the candidates belong to.</summary>
    public string? Host { get; init; }

    public IReadOnlyList<FeedCandidate> Candidates { get; init; } = [];
}
