namespace Tokama.Shared.Ai;

public static class AiCost
{
    private const decimal _perMillion = 1_000_000m;

    /// <summary>
    /// The USD cost of one call, unrounded (the caller rounds for display). Price one call at a time: the tier is
    /// chosen from that call's prompt size, so summing usage over calls and pricing the total would pick the wrong one.
    /// </summary>
    public static decimal Calculate(AiModel model, AiUsage usage)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(usage);

        long promptTokens = (long)usage.InputTokens + usage.CacheReadTokens + usage.CacheWriteTokens;
        var price = model.LongContext is { } tier && promptTokens > tier.AbovePromptTokens ? tier.Price : model.Price;
        return ((usage.InputTokens * price.InputPerMTok)
            + (usage.OutputTokens * price.OutputPerMTok)
            + (usage.CacheReadTokens * price.CacheReadPerMTok)
            + (usage.CacheWriteTokens * price.CacheWritePerMTok)) / _perMillion;
    }
}
