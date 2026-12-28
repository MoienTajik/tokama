namespace Tokama.Features.Pruning;

/// <summary>
/// What one pass did. <paramref name="ItemsDeleted"/> counts the items deleted by age, not those that went with their feed.
/// </summary>
internal sealed record PruneResult(int ItemsDeleted, int FeedsReturned, int FeedsDeleted);
