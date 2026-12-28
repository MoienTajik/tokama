using System.Globalization;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Feeds;
using Tokama.Shared.Text;

namespace Tokama.Features.Feeds;

/// <summary>
/// The words of the list, as pure functions of a row and the time. All dates are UTC. A weekday is never used: a feed
/// turns <c>failing</c> after more than five days, so "Friday" would soon mean last week's.
/// </summary>
internal static class FeedRowText
{
    public const string GoneText = "This feed no longer exists. Remove it, or add the site again to find its new feed.";

    public const string FirstReadText = "Reading it for the first time. This takes about a minute.";

    /// <summary>The days posts and picks are counted over. Items are kept longer, so pruning never cuts them.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(30);

    /// <summary>The items of a feed that its row is built from, the newest.</summary>
    public const int ItemsRead = 400;

    // Fewer days and posts than this say too little about a feed's pace.
    private const int _rateDays = 7;
    private const int _ratePosts = 5;

    // Below this many ranked articles, "none picked" is weak evidence.
    private const int _chipRanked = 20;

    public static string DisplayTitle(FeedRow row) => FeedTitle.Display(row.Title, row.SiteUrl, row.Url);

    public static bool IsProblem(FeedRow row) =>
        row.Status is FeedStatus.Failing or FeedStatus.Gone || (row.LastFetchedAt is null && row.ConsecutiveErrors > 0);

    public static string Chip(FeedRow row) => row.Status == FeedStatus.Gone
        ? "Gone"
        : Reason(row.LastErrorKind) switch
        {
            ProblemReason.Address => "Can’t read",
            ProblemReason.TooLarge => "Too large",
            _ => "Not updating",
        };

    /// <summary>Problem rows first, then by displayed title (ignoring case), then by id.</summary>
    /// <param name="busiestAt">When given, the rows with a rate at that moment come next, the highest first.</param>
    public static IEnumerable<FeedRow> Sort(IEnumerable<FeedRow> rows, DateTimeOffset? busiestAt = null) =>
        rows.OrderBy(r => IsProblem(r) ? 0 : 1)
            .ThenByDescending(r => busiestAt is { } now ? PostsPerDay(r, now) ?? -1 : 0)
            .ThenBy(DisplayTitle, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Id);

    /// <summary>The sentence of a problem row. Never raw error text.</summary>
    public static string ProblemText(FeedRow row, DateTimeOffset now)
    {
        if (row.Status == FeedStatus.Gone)
        {
            return GoneText;
        }

        var date = row.LastFetchedAt is { } since ? AgeText.Date(since, now) : null;
        return (Reason(row.LastErrorKind), date) switch
        {
            (ProblemReason.Address, null) => "Tokama can’t read a feed at this address. Remove it, then try adding the site’s home page: Tokama looks for a feed there.",
            (ProblemReason.Address, _) => $"Tokama hasn’t been able to read a feed at this address since {date}. Remove it, then try adding the site’s home page: Tokama looks for a feed there.",
            (ProblemReason.TooLarge, null) => "This feed is too large for Tokama to read. Remove it, then add a smaller feed from the same site if it has one.",
            (ProblemReason.TooLarge, _) => $"This feed has been too large for Tokama to read since {date}. Remove it, then add a smaller feed from the same site if it has one.",
            (_, null) => "The site hasn’t answered yet. Nothing to do: Tokama keeps trying.",
            _ => $"The site hasn’t answered since {date}. Tokama keeps trying. Remove the feed if the site has closed.",
        };
    }

    /// <summary>The line of a working row.</summary>
    public static string WorkingText(FeedRow row, DateTimeOffset now)
    {
        if (row.LastFetchedAt is null)
        {
            return FirstReadText;
        }

        if (row.NewestPostAt is not { } newest)
        {
            return "No new posts in the last 2 months";
        }

        var age = now - newest;
        if (age < TimeSpan.Zero)
        {
            age = TimeSpan.Zero;
        }

        if (AgeText.Recent(age) is { } recent)
        {
            return $"Newest post {recent}";
        }

        return age < TimeSpan.FromDays(30)
            ? $"Newest post {AgeText.Date(newest, now, withYear: false)}"
            : $"No new posts since {AgeText.Date(newest, now)}";
    }

    /// <summary>
    /// Posts a day, or null when the row says none: a feed with a problem or never read, without a post in the window,
    /// or one Tokama knows too little of.
    /// </summary>
    public static double? PostsPerDay(FeedRow row, DateTimeOffset now)
    {
        if (IsProblem(row) || row.LastFetchedAt is null || row.Posts == 0)
        {
            return null;
        }

        var since = row.OldestPostAt is { } oldest && oldest < row.CreatedAt ? oldest : row.CreatedAt;
        // At the limit the rows cover only the time since the oldest of them was seen, unless they still reach back to
        // the first read, whose entries were seen at once and span longer. A publish date says nothing here: one old
        // entry seen today would stretch the time.
        if (row.CutAt is { } cut && cut > row.CreatedAt.AddHours(24))
        {
            since = cut;
        }
        var days = Math.Clamp((now - since).TotalDays, 1, Window.TotalDays);
        return days >= _rateDays || row.Posts >= _ratePosts ? row.Posts / days : null;
    }

    public static string RateText(double postsPerDay)
    {
        var (posts, period) = postsPerDay >= 1 ? (postsPerDay, "day")
            : postsPerDay * 7 >= 1 ? (postsPerDay * 7, "week")
            : (postsPerDay * 30, "month");
        var n = Math.Max(1, (int)Math.Round(posts, MidpointRounding.AwayFromZero));
        return string.Create(CultureInfo.InvariantCulture, $"About {n} {(n == 1 ? "post" : "posts")} a {period}");
    }

    /// <summary>Many of the feed's articles were ranked and none picked: the chip says so.</summary>
    public static bool NothingPicked(FeedRow row, DateTimeOffset now) =>
        !IsSilent(row, now) && row.Ranked >= _chipRanked && row.Picked == 0;

    /// <summary>Null when the line says nothing of picks, or the chip already does.</summary>
    public static string? PicksText(FeedRow row, DateTimeOffset now) =>
        IsSilent(row, now) || row.Ranked == 0 || NothingPicked(row, now)
            ? null
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{Math.Min(row.Picked, row.Ranked)} of {row.Ranked} {(row.Ranked == 1 ? "article" : "articles")} picked");

    /// <summary>The number beside "Your feeds": the count, or "n of max" from nine tenths of the cap up.</summary>
    public static string CountText(int count, int max) =>
        count >= max * 9 / 10
            ? string.Create(CultureInfo.InvariantCulture, $"{count} of {max}")
            : count.ToString(CultureInfo.InvariantCulture);

    // Never read, or nothing new for the whole window: such a row says only when it last posted.
    private static bool IsSilent(FeedRow row, DateTimeOffset now) =>
        row.LastFetchedAt is null || row.NewestPostAt is not { } newest || now - newest >= Window;

    private enum ProblemReason
    {
        Wait,
        Address,
        TooLarge,
    }

    // What the reader can do: nothing, try the site's home page, or add a smaller feed.
    private static ProblemReason Reason(string? kind)
    {
        if (kind == "too_large")
        {
            return ProblemReason.TooLarge;
        }

        if (kind is "timeout" or "network" or "internal" or "http_408" or "http_429")
        {
            return ProblemReason.Wait;
        }

        if (kind is "parse" or "blocked" or "invalid_url" or "too_many_redirects")
        {
            return ProblemReason.Address;
        }

        if (kind is not null && kind.StartsWith("http_", StringComparison.Ordinal))
        {
            return int.TryParse(kind.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out var status) && status is >= 500 and <= 599
                ? ProblemReason.Wait
                : ProblemReason.Address;
        }

        return ProblemReason.Wait;
    }
}
