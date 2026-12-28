namespace Tokama.Shared.Ai;

public sealed record AiResult(string Text, string StopReason, AiUsage Usage);

/// <summary>Token counts as the API reports them: <see cref="InputTokens"/> excludes cache reads and writes.</summary>
public sealed record AiUsage(int InputTokens, int OutputTokens, int CacheReadTokens, int CacheWriteTokens);

/// <summary>
/// <see cref="MaxTokens"/> and <see cref="Refusal"/> are normalised across providers; every other value is the
/// provider's raw string.
/// </summary>
public static class AiStopReasons
{
    /// <summary>The answer was cut off (output cap or context window). Do not parse it.</summary>
    public const string MaxTokens = "max_tokens";

    /// <summary>The model or a safety filter declined to answer.</summary>
    public const string Refusal = "refusal";
}
