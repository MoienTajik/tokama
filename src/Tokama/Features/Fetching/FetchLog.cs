using Microsoft.Extensions.Logging;

namespace Tokama.Features.Fetching;

/// <summary>
/// Log lines of the fetching. They name a feed by its id only: never a URL, a host, a title or item text, because feed URLs
/// can carry private tokens. No line takes an exception object, because its message can quote feed text or a URL.
/// </summary>
internal static partial class FetchLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Fetched feed {FeedId}: {Result}, HTTP {StatusCode}, {NewItems} new items, {DurationMs} ms")]
    public static partial void Fetched(ILogger logger, long feedId, string result, int statusCode, int newItems, long durationMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Discarded the result for feed {FeedId}: its lease expired")]
    public static partial void Discarded(ILogger logger, long feedId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Feed {FeedId} moved permanently and was merged into feed {TargetFeedId}")]
    public static partial void Merged(ILogger logger, long feedId, long targetFeedId);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} feeds went back: their hosts are busy")]
    public static partial void GaveBack(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Feed {FeedId} failed in {Phase}: {ExceptionType} {SqlState}\n{StackTrace}")]
    public static partial void Failed(ILogger logger, long feedId, string phase, string exceptionType, string sqlState, string stackTrace);
}
