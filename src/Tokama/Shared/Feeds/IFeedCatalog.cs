namespace Tokama.Shared.Feeds;

/// <summary>How another slice adds feeds to what is followed. Implemented by Feeds, which owns the tables.</summary>
public interface IFeedCatalog
{
    /// <summary>The most feeds that can be followed.</summary>
    int Max { get; }

    /// <summary>
    /// Follows every address that is not followed yet, inserting the feeds Tokama does not have, due now.
    /// False, with nothing written, when that would pass <see cref="Max"/>. Never fetches. Runs in the caller's
    /// transaction (the request's <c>TokamaDbContext</c>). Every address must pass <c>WebAddress</c>.
    /// </summary>
    Task<bool> FollowAsync(IReadOnlyCollection<Uri> feedUrls, CancellationToken ct);
}
