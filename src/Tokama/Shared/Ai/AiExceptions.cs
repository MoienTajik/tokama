namespace Tokama.Shared.Ai;

/// <summary>
/// Base of every provider failure. Messages are fixed strings and there is never an inner exception: an SDK exception's
/// message and <c>ToString()</c> hold the response body, which can echo the key or the prompt.
/// </summary>
public abstract class AiException : Exception
{
    protected AiException(string providerId, string message)
        : base(message)
    {
        ProviderId = providerId;
    }

    public string ProviderId { get; }
}

public sealed class AiInvalidKeyException(string providerId) : AiException(providerId, "The AI provider refused the API key.");

public sealed class AiPermissionDeniedException(string providerId) : AiException(providerId, "The API key may not use this model or operation.");

public sealed class AiRateLimitedException(string providerId, TimeSpan? retryAfter) : AiException(providerId, "The AI provider rate-limited the request.")
{
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <summary>The key's account has no credit left or has reached its spend limit. Retrying cannot help; the key is fine.</summary>
public sealed class AiQuotaExhaustedException(string providerId)
    : AiException(providerId, "The API key's account has no credit left or has reached its spend limit.");

public sealed class AiOverloadedException(string providerId) : AiException(providerId, "The AI provider is overloaded.");

public sealed class AiContextTooLongException(string providerId) : AiException(providerId, "The prompt is longer than the model's context window.");

public sealed class AiTimeoutException(string providerId) : AiException(providerId, "The AI provider did not answer in time.");

/// <summary><see cref="Status"/> is null when there was no HTTP response.</summary>
public sealed class AiProviderErrorException(string providerId, int? status) : AiException(providerId, "The AI provider call failed.")
{
    public int? Status { get; } = status;
}
