using Microsoft.Extensions.Logging;

namespace Tokama.Features.Pruning;

/// <summary>Counts, file names of the app's own copies and fixed words only: no URL, title or id.</summary>
internal static partial class PruningLog
{
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Pruning pass: {ItemsDeleted} items deleted, {FeedsOrphaned} feeds orphaned, {FeedsReturned} feeds followed again, "
            + "{FeedsDeleted} feeds deleted, {SaveTextsDeleted} saved texts deleted, completed {Completed}, {DurationMs} ms")]
    public static partial void Passed(
        ILogger logger, int itemsDeleted, int feedsOrphaned, int feedsReturned, int feedsDeleted, int saveTextsDeleted, bool completed, long durationMs);

    [LoggerMessage(Level = LogLevel.Information, Message = "Nightly copy written: {Name}, {Megabytes} MB, {DurationMs} ms")]
    public static partial void Copied(ILogger logger, string name, long megabytes, long durationMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Old copies of the database could not be removed: {Error}")]
    public static partial void OldCopiesStay(ILogger logger, string error);

    [LoggerMessage(Level = LogLevel.Error, Message = "The nightly copy failed: {Reason}")]
    public static partial void CopyFailed(ILogger logger, string reason);
}
