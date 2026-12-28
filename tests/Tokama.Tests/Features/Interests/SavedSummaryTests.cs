using Tokama.Features.Interests;
using Tokama.Shared.Interests;

namespace Tokama.Tests.Features.Interests;

public sealed class SavedSummaryTests
{
    private const string _threeTabs = "### Home\n- [high] A: x\n- [high] B: x\n### Running\n- [med] C: x\n### Cooking\n- [med] D: x\n- [low] E: x";

    public static TheoryData<string, string> Cases() => new()
    {
        // text, expected
        { _threeTabs, "Saved. Tokama read 5 topics in 3 tabs: Home, Running, Cooking. Your next digest uses this list." },
        { "### Home\n- [high] A: x\n- [high] B: x", "Saved. Tokama read 2 topics under one heading. Add a second ### heading to get tabs. Your next digest uses this list." },
        { "- [high] A: x\n- [high] B: x\n- [low] C: x\n- [low] D: x\n- [low] E: x", "Saved. Tokama read 5 topics. Add ### headings above them to get tabs. Your next digest uses this list." },
        { "- [high] A: x", "Saved. Tokama read 1 topic. Add ### headings above it to get tabs. Your next digest uses this list." },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_summary_says_what_was_read(string text, string expected) =>
        Assert.Equal(expected, SavedSummary.Text(InterestsParser.Parse(text), form: false));

    [Fact]
    public void The_form_with_one_tab_names_it() => Assert.Equal(
        "Saved. Tokama read 1 topic in one tab: Home. Your next digest uses this list.",
        SavedSummary.Text(InterestsParser.Parse("### Home\n- [high] A: b"), form: true));
}
