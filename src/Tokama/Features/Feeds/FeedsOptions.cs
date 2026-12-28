using System.ComponentModel.DataAnnotations;

namespace Tokama.Features.Feeds;

public sealed class FeedsOptions
{
    /// <summary>The most feeds that can be followed. It bounds what the fetcher has to read.</summary>
    [Range(1, 100_000)]
    public int Max { get; set; } = 200;
}
