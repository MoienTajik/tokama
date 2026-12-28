namespace Tokama.Features.Feeds;

/// <summary>The fixed limits of the slice. The cap on followed feeds is <see cref="FeedsOptions.Max"/>, not here.</summary>
internal static class FeedsLimits
{
    /// <summary>Each <c>SafeHttpClient.GetAsync</c> call counts as one; SafeHttp's own redirect limit applies inside each call.</summary>
    public const int MaxRequestsPerAdd = 6;

    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    public const long MaxBodyBytes = 5 * 1024 * 1024;

    public const string Accept =
        "application/rss+xml, application/atom+xml, application/feed+json, application/json;q=0.9, text/html;q=0.8, */*;q=0.5";

    /// <summary>
    /// Tried in order on the origin when a page links no feed. Five paths, so the page plus all five is exactly
    /// <see cref="MaxRequestsPerAdd"/> requests.
    /// </summary>
    public static readonly string[] WellKnownPaths = ["/feed", "/feed.xml", "/rss.xml", "/atom.xml", "/index.xml"];

    public const int MaxCandidates = 10;

    public const int MaxInputLength = 2048;

    public const int TitleMax = 300;

    public const int CandidateTitleMax = 120;

    public const int InvalidShownMax = 200;

    public const long OpmlMaxBytes = 1_048_576;

    public const int OpmlMaxOutlines = 500;

    public const int OpmlMaxCharacters = 2_000_000;

    /// <summary>How long a removed feed can be followed again.</summary>
    public static readonly TimeSpan UndoWindow = TimeSpan.FromMinutes(10);
}
