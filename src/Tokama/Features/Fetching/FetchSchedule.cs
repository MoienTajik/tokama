using Tokama.Shared.Text;

namespace Tokama.Features.Fetching;

/// <summary>When a feed is fetched next, and what the feed's address becomes after a permanent redirect. Pure.</summary>
internal static class FetchSchedule
{
    public const int FailingAfter = 10;
    public const int MaxUrlLength = 2048;

    public static readonly TimeSpan Floor = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan Ceiling = TimeSpan.FromHours(24);
    public static readonly TimeSpan Default = TimeSpan.FromHours(1);

    /// <summary>The longest wait that a feed's own rhythm can cause. What a server asks for can be longer, up to <see cref="Ceiling"/>.</summary>
    public static readonly TimeSpan QuietCeiling = TimeSpan.FromHours(2);

    /// <summary>A feed is not fetched again sooner than this many times what its last fetch took, up to 24 hours.</summary>
    private const int _slowFactor = 200;

    /// <summary>
    /// After a success: the median gap between the newest items' dates, at most <see cref="QuietCeiling"/>, and never less
    /// than <c>max-age</c>, <c>Retry-After</c> or 200 times <paramref name="took"/>, within 15 minutes to 24 hours.
    /// <paramref name="newestFirst"/> holds the 10 newest <c>published_at</c> values.
    /// </summary>
    public static TimeSpan Interval(IReadOnlyList<DateTimeOffset> newestFirst, TimeSpan? maxAge, TimeSpan? retryAfter, TimeSpan took)
    {
        var gaps = new List<TimeSpan>();
        for (var i = 0; i + 1 < newestFirst.Count; i++)
        {
            var gap = newestFirst[i] - newestFirst[i + 1];
            if (gap > TimeSpan.Zero)
            {
                gaps.Add(gap);
            }
        }

        var adaptive = Default;
        if (gaps.Count > 0)
        {
            gaps.Sort();
            var middle = gaps.Count / 2;
            adaptive = gaps.Count % 2 == 1 ? gaps[middle] : (gaps[middle - 1] + gaps[middle]) / 2;
        }

        var wanted = new[] { adaptive < QuietCeiling ? adaptive : QuietCeiling, maxAge ?? TimeSpan.Zero, retryAfter ?? TimeSpan.Zero, took * _slowFactor }.Max();
        return Clamp(wanted, Floor, Ceiling);
    }

    /// <summary>After error number <paramref name="errors"/> in a row: 1, 2, 4, 8, 16, then 24 hours. A longer <c>Retry-After</c> wins, and so does 200 times <paramref name="took"/>, up to 24 hours.</summary>
    public static TimeSpan Backoff(int errors, TimeSpan? retryAfter, TimeSpan took)
    {
        var backoff = errors >= 6 ? Ceiling : TimeSpan.FromHours(1 << (errors - 1));
        return Clamp(new[] { backoff, retryAfter ?? TimeSpan.Zero, took * _slowFactor }.Max(), Floor, Ceiling);
    }

    public static bool IsFailing(int errors) => errors >= FailingAfter;

    /// <summary>True when both addresses are on the same host and port. A feed row is renamed only then: a row
    /// never takes an address on a host that its items did not come from.</summary>
    public static bool SameHostAndPort(string currentUrl, string target)
    {
        var a = new Uri(currentUrl);
        var b = new Uri(target);
        return string.Equals(a.IdnHost, b.IdnHost, StringComparison.OrdinalIgnoreCase)
            && (a.Port == b.Port || (a.IsDefaultPort && b.IsDefaultPort));
    }

    /// <summary>
    /// The new canonical address of a feed after a permanent redirect, or null to keep the old one. Ignored: a missing or
    /// unusable target, one longer than 2,048 characters, a move from https to http (a feed is never moved off TLS), and
    /// the address the feed has already.
    /// </summary>
    public static string? PermanentTarget(string currentUrl, Uri? permanent)
    {
        if (permanent is null)
        {
            return null;
        }

        string target;
        try
        {
            target = CanonicalUrl.ForFeed(permanent);
        }
        catch (ArgumentException)
        {
            return null;
        }

        if (target.Length > MaxUrlLength ||
            (currentUrl.StartsWith("https://", StringComparison.Ordinal) && target.StartsWith("http://", StringComparison.Ordinal)))
        {
            return null;
        }

        return string.Equals(target, currentUrl, StringComparison.Ordinal) ? null : target;
    }

    private static TimeSpan Clamp(TimeSpan value, TimeSpan min, TimeSpan max) => value < min ? min : value > max ? max : value;
}
