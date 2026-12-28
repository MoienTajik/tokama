using Tokama.Shared.Ai;

namespace Tokama.Tests.Shared.Ai;

public sealed class PromptTextTests
{
    [Theory]
    [InlineData("", 0)]
    [InlineData("A plain line ~", 14)]
    [InlineData("\"\\", 4)] // a quote and a backslash
    [InlineData("\n", 6)]
    [InlineData("\u007f", 6)]
    [InlineData("\u067e", 6)] // a Persian letter
    [InlineData("\U0001F600", 12)] // an emoji is two UTF-16 units
    public void The_wire_length_counts_what_escaping_makes_of_a_text(string text, int length) =>
        Assert.Equal(length, PromptText.WireLength(text));
}
