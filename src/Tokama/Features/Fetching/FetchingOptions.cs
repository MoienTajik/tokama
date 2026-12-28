using System.ComponentModel.DataAnnotations;

namespace Tokama.Features.Fetching;

/// <summary>Section <c>Fetching</c>. Every option has a default in code; the last three are for tests and stay at their defaults in production.</summary>
internal sealed class FetchingOptions
{
    /// <summary>
    /// New items one feed may store in 24 hours, its first read included, so that no feed can fill the database. Always
    /// more than one read stores, or a feed would stop for a day after its first one.
    /// </summary>
    [Range(ItemMapper.MaxItemsPerFetch + 1, 1_000)]
    public int MaxNewItemsPerDay { get; set; } = 300;

    /// <summary>
    /// Feeds fetched at once. A claim runs only while a place is free, so fetching holds at most this many database
    /// connections. Every fetch in flight also holds its feed in memory.
    /// </summary>
    [Range(1, 8)]
    public int Parallelism { get; set; } = 8;

    /// <summary>False stops the reading of article pages: no page is queued and none is requested.</summary>
    public bool ReadPages { get; set; } = true;

    /// <summary>Least time between two requests to one host.</summary>
    [Range(typeof(TimeSpan), "00:00:00", "00:00:05")]
    public TimeSpan MinHostGap { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>The whole request: every hop and the body.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:00:30")]
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// After decompression. Not higher than 8 MiB: a feed with an undefined entity is read twice, and at 10 MiB, 8 such
    /// feeds at once ran out of memory in a process with 1 GB.
    /// </summary>
    [Range(1024, 8_388_608)]
    public long MaxBodyBytes { get; set; } = 8 * 1024 * 1024;
}
