using Tokama.Shared.Ai;

namespace Tokama.Features.Digests.Run;

/// <summary>
/// Which failure is worth one more request. A timeout, or a failure without a response, is never retried: the request
/// may have reached the model and been billed.
/// </summary>
internal static class RetryPolicy
{
    private static readonly TimeSpan _defaultWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _maxWait = TimeSpan.FromSeconds(60);

    /// <summary>How long to wait before the run's one retry; null when this failure gets none.</summary>
    public static TimeSpan? WaitFor(AiException e, bool retryUsed, TimeSpan remaining)
    {
        TimeSpan? wait = e switch
        {
            AiRateLimitedException limited => limited.RetryAfter ?? _defaultWait,
            AiOverloadedException or AiProviderErrorException { Status: >= 500 and <= 599 } => _defaultWait,
            _ => null,
        };
        return retryUsed || wait > _maxWait || wait >= remaining ? null : wait;
    }
}
