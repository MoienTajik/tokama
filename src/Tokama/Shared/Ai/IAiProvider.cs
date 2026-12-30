namespace Tokama.Shared.Ai;

/// <summary>
/// One AI vendor. The user's API key is a parameter of every call and is never stored by an implementation.
/// Failures surface as <see cref="AiException"/> subclasses with fixed messages; caller cancellation surfaces as
/// <see cref="OperationCanceledException"/>.
/// </summary>
public interface IAiProvider
{
    string Id { get; }                              // "anthropic"

    IReadOnlyList<AiModel> Models { get; }          // tested models only, disabled ones included with their flag

    /// <summary>
    /// Asks the model for the smallest answer there is, because only a real request shows whether the account can pay.
    /// Sends at most one request and never retries. A failure is an outcome, not an exception.
    /// </summary>
    Task<KeyCheck> CheckKeyAsync(string apiKey, string modelId, CancellationToken ct);

    /// <summary>
    /// Returns the model's raw text. Parsing it is the caller's job. Sends at most one request and never retries.
    /// A call lasts at most the provider's <c>Timeout</c>. Callers decide what to retry.
    /// </summary>
    Task<AiResult> CompleteAsync(AiRequest request, string apiKey, CancellationToken ct);
}
