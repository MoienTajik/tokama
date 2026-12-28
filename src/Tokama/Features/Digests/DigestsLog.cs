using Microsoft.Extensions.Logging;

namespace Tokama.Features.Digests;

/// <summary>
/// Every log line of the slice: ids, counts and fixed strings only. Never the key, the prompt, the interests, item or
/// model text, a URL or an exception message.
/// </summary>
internal static partial class DigestsLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Digest started: user {UserId}, profile {ProfileId}, digest {DigestId}, trigger {Trigger}, window {WindowHours} hours")]
    public static partial void Started(this ILogger logger, long userId, long profileId, long digestId, string trigger, double windowHours);

    [LoggerMessage(Level = LogLevel.Information, Message = "Digest skipped: user {UserId}, profile {ProfileId}, digest {DigestId}: {ErrorKind}")]
    public static partial void Skipped(this ILogger logger, long userId, long profileId, long digestId, string errorKind);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Digest failed: user {UserId}, profile {ProfileId}, digest {DigestId}: {ErrorKind}")]
    public static partial void Failed(this ILogger logger, long userId, long profileId, long digestId, string errorKind);

    [LoggerMessage(Level = LogLevel.Information, Message = "Digest finished: user {UserId}, profile {ProfileId}, digest {DigestId}, status {Status}, error {ErrorKind}, items {Considered}, picks {Picks}, rounds {Rounds}, tokens in {InputTokens} out {OutputTokens}, cost {CostUsd} USD, {ElapsedMs} ms")]
    public static partial void Finished(
        this ILogger logger, long userId, long profileId, long digestId, string status, string? errorKind, int considered,
        int picks, int rounds, int inputTokens, int outputTokens, decimal costUsd, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Information, Message = "Digest repair round: user {UserId}, profile {ProfileId}, digest {DigestId}, round {Round}, rejected before it: {Rejections}")]
    public static partial void RepairRound(this ILogger logger, long userId, long profileId, long digestId, int round, string rejections);

    [LoggerMessage(Level = LogLevel.Information, Message = "Digest repair stopped: user {UserId}, profile {ProfileId}, digest {DigestId}, round {Round}: {ErrorKind}")]
    public static partial void RepairStopped(this ILogger logger, long userId, long profileId, long digestId, int round, string errorKind);

    [LoggerMessage(Level = LogLevel.Information, Message = "Digest skipped picks: user {UserId}, profile {ProfileId}, digest {DigestId}: {Warnings}")]
    public static partial void WarningsSkipped(this ILogger logger, long userId, long profileId, long digestId, string warnings);

    [LoggerMessage(Level = LogLevel.Information, Message = "Digest retrying: user {UserId}, profile {ProfileId}, digest {DigestId}, {Failure}, waiting {WaitSeconds} s")]
    public static partial void Retrying(this ILogger logger, long userId, long profileId, long digestId, string failure, double waitSeconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Digest save failed, trying once more: user {UserId}, profile {ProfileId}, digest {DigestId}, {Failure}")]
    public static partial void SaveRetried(this ILogger logger, long userId, long profileId, long digestId, string failure);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Digest usage not saved yet: user {UserId}, profile {ProfileId}, digest {DigestId}, {Failure}")]
    public static partial void UsageNotSaved(this ILogger logger, long userId, long profileId, long digestId, string failure);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Digest lease lost, results dropped: user {UserId}, profile {ProfileId}, digest {DigestId}")]
    public static partial void LeaseLost(this ILogger logger, long userId, long profileId, long digestId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Digest not attempted after two abandoned runs: user {UserId}, profile {ProfileId}, digest {DigestId}")]
    public static partial void StoppedAfterAbandoned(this ILogger logger, long userId, long profileId, long digestId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Digest schedule is broken, next try in a day: user {UserId}, profile {ProfileId}, digest {DigestId}")]
    public static partial void ScheduleBroken(this ILogger logger, long userId, long profileId, long digestId);

    // The exception is not passed on: its message can quote row values. The type and the stack say where it broke.
    [LoggerMessage(Level = LogLevel.Error, Message = "Digest run crashed: user {UserId}, profile {ProfileId}, digest {DigestId}: {Failure}\n{Stack}")]
    public static partial void RunCrashed(this ILogger logger, long userId, long profileId, long digestId, string failure, string? stack);

    [LoggerMessage(Level = LogLevel.Information, Message = "Run now: user {UserId}, profile {ProfileId}: {Outcome}")]
    public static partial void RunNow(this ILogger logger, long userId, long profileId, string outcome);
}
