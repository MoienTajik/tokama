using Microsoft.Extensions.Logging;

namespace Tokama.Features.Pruning;

/// <summary>Counts only: no URL, title or id.</summary>
internal static partial class PruningLog
{
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Pruning pass: {ItemsDeleted} items deleted, {FeedsOrphaned} feeds orphaned, {FeedsReturned} feeds followed again, "
            + "{FeedsDeleted} feeds deleted, {SaveTextsDeleted} saved texts deleted, completed {Completed}, {DurationMs} ms")]
    public static partial void Passed(
        ILogger logger, int itemsDeleted, int feedsOrphaned, int feedsReturned, int feedsDeleted, int saveTextsDeleted, bool completed, long durationMs);
}
