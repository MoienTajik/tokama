using Microsoft.Extensions.Logging;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Notifications;

/// <summary>Ids and safe codes only: never an address, a subject, a title, a token or a key.</summary>
internal static partial class NotificationsLog
{
    [LoggerMessage(Level = LogLevel.Information, Message =
        "Notification {NotificationId} ({Kind}, user {UserId}, digest {DigestId}, book {BookId}) is {Status}: attempt {Attempts}, error {ErrorName}, next try {NextAttemptAt}")]
    public static partial void Saved(
        this ILogger logger, long notificationId, NotificationKind kind, long userId, long? digestId, long? bookId,
        NotificationStatus status, int attempts, string? errorName, DateTimeOffset? nextAttemptAt);

    [LoggerMessage(Level = LogLevel.Error, Message = "Notification {NotificationId} could not be built")]
    public static partial void BuildFailed(this ILogger logger, Exception exception, long notificationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notification {NotificationId}: the lease was lost, the result is dropped")]
    public static partial void LeaseLost(this ILogger logger, long notificationId);
}
