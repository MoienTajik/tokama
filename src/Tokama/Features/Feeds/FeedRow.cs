using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Feeds;

/// <summary>What one row of the list is built from: a direct subscription joined to its feed.</summary>
/// <param name="Posts">Dated posts published in the last 30 days.</param>
/// <param name="OldestPostAt">The oldest dated post among the rows read.</param>
/// <param name="Ranked">The reader's articles of this feed that a digest of the last 30 days sent to the model.</param>
/// <param name="Picked">How many of those the reader's digests picked.</param>
/// <param name="CutAt">When the rows read reach the limit: the time the oldest of them was first seen.</param>
public sealed record FeedRow(
    long Id,
    string Url,
    string? Title,
    string? SiteUrl,
    FeedStatus Status,
    string? LastErrorKind,
    int ConsecutiveErrors,
    DateTimeOffset? LastFetchedAt,
    DateTimeOffset? NewestPostAt,
    DateTimeOffset CreatedAt,
    int Posts,
    DateTimeOffset? OldestPostAt,
    int Ranked,
    int Picked,
    DateTimeOffset? CutAt = null)
{
    /// <summary>Null when the feed has no stored icon.</summary>
    public string? IconVersion { get; init; }
}

/// <summary>One feed of an OPML download.</summary>
public sealed record ExportRow(string Url, string? Title, string? SiteUrl);

/// <summary>A feed row that already exists, found by its address.</summary>
/// <param name="Id">The row.</param>
/// <param name="Status">Its state.</param>
/// <param name="AtHome">It is read from the own network, with the owner's permission.</param>
/// <param name="Followed">The owner follows it.</param>
public sealed record ExistingFeed(long Id, FeedStatus Status, bool AtHome, bool Followed);

public enum SubscribeResult
{
    Added,
    AlreadyFollowing,
    AtCap,
}

public sealed record ImportCounts(int Added, int Already, int OverCap);

/// <summary>A host on the own network that the owner allowed, as the page shows it.</summary>
/// <param name="Id">The row.</param>
/// <param name="Host">The name or address.</param>
/// <param name="Port">The port.</param>
/// <param name="Address">Host and port as a person reads them.</param>
public sealed record HomeHostRow(long Id, string Host, int Port, string Address);
