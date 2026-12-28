namespace Tokama.Shared.Ai;

/// <summary>
/// A tested model. <see cref="ContextTokens"/> and <see cref="MaxOutputTokens"/> are exact: digests size their
/// excerpt budget from them. <see cref="LongContext"/> is the higher price tier some models have for big prompts.
/// </summary>
public sealed record AiModel(
    string Id, string DisplayName, bool Enabled, int ContextTokens, int MaxOutputTokens, AiPrice Price,
    AiLongContextPrice? LongContext = null);

/// <summary>USD per million tokens.</summary>
public sealed record AiPrice(decimal InputPerMTok, decimal OutputPerMTok, decimal CacheReadPerMTok, decimal CacheWritePerMTok);

/// <summary>
/// The prices of a call whose prompt (input plus cache read plus cache write tokens) is strictly above
/// <see cref="AbovePromptTokens"/>. They replace all four base prices, output included.
/// </summary>
public sealed record AiLongContextPrice(int AbovePromptTokens, AiPrice Price);
