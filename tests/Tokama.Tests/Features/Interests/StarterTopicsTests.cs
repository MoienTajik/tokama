using Tokama.Features.Interests;
using Tokama.Shared.Interests;

namespace Tokama.Tests.Features.Interests;

public sealed class StarterTopicsTests
{
    private const string _block = "### Sea\n- [high] Tides: x";

    [Theory]
    [InlineData(
        "### Home\n- [high] A: b\n\n## Skip or downrank\nAds.",
        "### Home\n- [high] A: b\n\n" + _block + "\n\n## Skip or downrank\nAds.")]
    [InlineData("### Home\n- [high] A: b\nProduction stack: none\n", "### Home\n- [high] A: b\nProduction stack: none\n\n" + _block)]
    [InlineData("## Who I am\nMe.\n\n## Skip or downrank", "## Who I am\nMe.\n\n## Skip or downrank\n\n" + _block)]
    [InlineData("", _block)]
    public void The_block_lands_among_the_topics(string text, string expected) =>
        Assert.Equal(expected, StarterTopics.Insert(text, _block));

    public static TheoryData<string, string[], string[], bool> OfferCases()
    {
        static string[] Names(int count) => [.. Enumerable.Range(0, count).Select(n => $"T{n}")];
        return new()
        {
            { "the plain case", ["Home"], ["A"], true },
            { "a tab with the label, in any case", ["SEA"], ["A"], false },
            { "the heading renamed with its topics kept", ["Ocean"], ["Tides", "Waves"], false },
            { "one topic name under another tab", ["Home"], ["waves"], false },
            { "12 tabs", Names(12), ["A"], false },
            { "99 topics and a tag with 2", ["Home"], Names(99), false },
            { "98 topics and a tag with 2", ["Home"], Names(98), true },
        };
    }

    [Theory]
    [MemberData(nameof(OfferCases))]
    public void A_tag_is_offered_only_when_a_save_would_take_it(string name, string[] tabs, string[] topics, bool offered)
    {
        var tag = InterestsLayout.Tab("Sea", "- [high] Tides: x\n- [low] Waves: y");

        Assert.True(offered == StarterTopics.CanAdd(tabs, topics, tag), name);
    }

    [Fact]
    public void Two_blocks_in_a_row_stay_before_the_next_section_in_order()
    {
        var once = StarterTopics.Insert(InterestsTemplate.Text, _block);

        var twice = StarterTopics.Insert(once, "### Sky\n- [low] Clouds: y");

        var parsed = InterestsParser.Parse(twice);
        Assert.Empty(parsed.Problems);
        Assert.Equal(["Home", "Running", "Cooking", "Sea", "Sky"], parsed.Groups.Select(g => g.Label));
        Assert.Contains("- [low] Clouds: y\n\n## Skip or downrank\n", twice, StringComparison.Ordinal);
    }
}
