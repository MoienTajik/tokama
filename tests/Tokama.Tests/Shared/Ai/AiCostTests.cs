using Tokama.Shared.Ai;

namespace Tokama.Tests.Shared.Ai;

public sealed class AiCostTests
{
    private static readonly AiModel _sonnet = new(
        "claude-sonnet-5-6", "Claude Sonnet 5.6", true, 1_000_000, 128_000, new AiPrice(2.00m, 10.00m, 0.10m, 2.50m));

    private static readonly AiModel _haiku = new(
        "claude-haiku-5-5", "Claude Haiku 5.5", false, 1_000_000, 128_000, new AiPrice(0.10m, 0.50m, 0.01m, 0.125m),
        new AiLongContextPrice(100_000, new AiPrice(0.50m, 2.50m, 0.05m, 0.625m)));

    [Theory]
    [InlineData(0, 0, 0, 0, "0")]
    [InlineData(1_000_000, 0, 0, 0, "2.00")]
    [InlineData(0, 1_000_000, 0, 0, "10.00")]
    [InlineData(0, 0, 1_000_000, 0, "0.10")]
    [InlineData(0, 0, 0, 1_000_000, "2.50")]
    [InlineData(1200, 340, 4096, 2048, "0.0113296")]
    [InlineData(900_000, 0, 0, 0, "1.80")] // Sonnet has no long-context tier
    public void Sonnet_prices_each_token_kind(int input, int output, int cacheRead, int cacheWrite, string expected)
    {
        var cost = AiCost.Calculate(_sonnet, new AiUsage(input, output, cacheRead, cacheWrite));

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), cost);
    }

    [Theory]
    [InlineData(100_000, 0, 0, 1_000, "0.0105")] // exactly at the threshold is still the base tier
    [InlineData(100_001, 0, 0, 1_000, "0.0525005")]
    [InlineData(1_000, 59_000, 40_000, 2_000, "0.00669")]
    [InlineData(1_000, 60_000, 40_000, 2_000, "0.0335")] // cache reads and writes count towards the prompt, and the output price moves too
    public void Haiku_switches_every_price_to_the_long_context_tier_above_the_threshold(
        int input, int cacheRead, int cacheWrite, int output, string expected)
    {
        var cost = AiCost.Calculate(_haiku, new AiUsage(input, output, cacheRead, cacheWrite));

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), cost);
    }
}
