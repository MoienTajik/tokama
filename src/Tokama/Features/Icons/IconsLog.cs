using Microsoft.Extensions.Logging;

namespace Tokama.Features.Icons;

/// <summary>No message holds an address or a host.</summary>
internal static partial class IconsLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Icon of feed {FeedId}: {Outcome}, {Requests} requests, {DurationMs} ms")]
    public static partial void Checked(ILogger logger, long feedId, string outcome, int requests, long durationMs);

    [LoggerMessage(Level = LogLevel.Error, Message = "Icon of feed {FeedId} failed: {ErrorType}{StackTrace}")]
    public static partial void Failed(ILogger logger, long feedId, string errorType, string stackTrace);
}
