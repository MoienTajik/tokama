using Tokama.Features.Saves;

namespace Tokama.Tests.Features.Saves;

/// <summary>The reading time of a saved page.</summary>
public sealed class SaveContentTests
{
    // 230 words or 500 wide characters a minute; a run without a space also counts as one word.
    [Theory]
    [InlineData("word ", 2300, "", 0, 10)]
    [InlineData("word ", 2301, "", 0, 11)]
    [InlineData("", 0, "あ", 100_000, 201)]
    [InlineData("word ", 2299, "漢", 5000, 20)]
    [InlineData("", 0, "ア", 1000, 3)]
    [InlineData("", 0, "한", 1000, 3)]
    [InlineData("", 0, "\U00020000", 1000, 3)]
    [InlineData("", 0, "é", 1000, 1)]
    [InlineData("", 0, "あ", 199, 0)] // too little text to keep: no reading time is shown
    [InlineData("", 0, "", 0, 0)]
    public void Words_and_wide_characters_are_counted_each_at_their_own_speed(string word, int words, string character, int characters, int minutes)
    {
        var text = string.Concat(Enumerable.Repeat(word, words)) + string.Concat(Enumerable.Repeat(character, characters));

        var content = SaveContent.From(new SaveRequest("https://example.org/a", "t", "page", text, null));

        Assert.Equal(minutes, content!.ReadMinutes);
    }
}
