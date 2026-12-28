namespace Tokama.Shared.Ai;

/// <summary>
/// Why work that calls a model did not succeed: the stored <c>error_kind</c> values that digests and save notes share.
/// The pages and the notification texts key off these strings.
/// </summary>
public static class AiErrorKinds
{
    public const string NoKey = "no_key";
    public const string KeyInvalid = "key_invalid";
    public const string KeyUnreadable = "key_unreadable";
    public const string ModelUnavailable = "model_unavailable";
    public const string BadModelAnswer = "bad_model_answer";
    public const string AnswerTruncated = "answer_truncated";
    public const string AiRateLimited = "ai_rate_limited";
    public const string AiOverloaded = "ai_overloaded";
    public const string AiQuotaExhausted = "ai_quota_exhausted";
    public const string AiPermissionDenied = "ai_permission_denied";
    public const string AiRefused = "ai_refused";
    public const string AiError = "ai_error";
    public const string Timeout = "timeout";
    public const string Abandoned = "abandoned";

    /// <summary>The one mapping from a provider failure to an error kind.</summary>
    public static string From(AiException e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return e switch
        {
            AiInvalidKeyException => KeyInvalid,
            AiPermissionDeniedException => AiPermissionDenied,
            AiQuotaExhaustedException => AiQuotaExhausted,
            AiRateLimitedException => AiRateLimited,
            AiOverloadedException => AiOverloaded,
            AiTimeoutException => Timeout,
            _ => AiError,
        };
    }
}
