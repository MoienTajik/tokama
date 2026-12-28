using System.Globalization;
using Tokama.Features.ApiKeys;

namespace Tokama.Tests.Features.ApiKeys;

public sealed class SpendTextTests
{
    [Theory]
    [InlineData("0", "0", null)]
    [InlineData("4.12", "0", "Digests cost about $4.12 so far in January. Your Anthropic bill has the exact amount.")]
    [InlineData("4.12", "9.8", "Digests cost about $4.12 so far in January, and $9.80 in December. Your Anthropic bill has the exact amount.")]
    [InlineData("0", "9.8", "Digests cost about $9.80 in December, and nothing yet in January. Your Anthropic bill has the exact amount.")]
    [InlineData("0.004", "0", "Digests cost less than $0.01 so far in January. Your Anthropic bill has the exact amount.")]
    [InlineData("0.005", "0.004", "Digests cost about $0.01 so far in January, and less than $0.01 in December. Your Anthropic bill has the exact amount.")]
    public void The_line_names_the_months_that_cost_something(string thisMonth, string lastMonth, string? expected)
    {
        var now = new DateTimeOffset(2027, 1, 1, 0, 30, 0, TimeSpan.Zero);

        var line = SpendText.Line(
            decimal.Parse(thisMonth, CultureInfo.InvariantCulture), decimal.Parse(lastMonth, CultureInfo.InvariantCulture), now, "Anthropic");

        Assert.Equal(expected, line);
    }
}
