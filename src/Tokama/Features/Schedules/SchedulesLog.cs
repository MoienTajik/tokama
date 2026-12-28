using Microsoft.Extensions.Logging;

namespace Tokama.Features.Schedules;

internal static partial class SchedulesLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Schedule saved for user {UserId}, profile {ProfileId}; next digest due {NextDueAt:O}")]
    public static partial void Saved(ILogger logger, long userId, long profileId, DateTimeOffset nextDueAt);
}
