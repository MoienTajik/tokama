using Tokama.Features.Interests;
using Tokama.Shared.Interests;

namespace Tokama.Tests.Features.Interests;

public sealed class InterestsInputTests
{
    private const string _topic = "- [high] Foo: x";
    private const string _noTopic = "Add at least one topic line, like “- [high] Topic: details”.";
    private const string _length = "Your list is 20,001 characters long. The limit is 20,000, so shorten it, then save.";
    private const string _nul = "Your list has a hidden character that can't be saved, usually from pasted text. Paste it again as plain text, then save.";

    public static TheoryData<string?, string[]> Cases() => new()
    {
        { null, [_noTopic] },
        { "", [_noTopic] },
        { _topic, [] },
        { "- [high] Foo: x\n- [low] foo: y", ["Topic “Foo” appears twice. Keep one."] },
        { "- [high] Actively exploited vulnerabilities in anything.", ["“Actively exploited vulnerabilities in anything” needs to know what you use. Add a line such as “Production stack: iPhone, Windows 11”."] },
        { string.Join('\n', Enumerable.Range(1, 13).Select(n => $"### H{n}\n- [high] T{n}: x")),
          ["Use at most 12 headings above topic lines (found 13). Each one becomes a tab on your digest."] },
        // The length comes first and the parser is not called: no "add a topic line" message.
        { new string('a', 20_001), [_length] },
        { _topic + new string('a', 20_001 - _topic.Length - 1) + "\0", [_length] },
        { _topic + "\0", [_nul] },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Check_shows_the_first_failing_rule(string? posted, string[] expected) =>
        Assert.Equal(expected, InterestsInput.Check(posted).Problems);

    private static string NotATopic(int line) =>
        $"Line {line} starts like a topic but isn’t one. Write it like “- [high] Topic: details”.";

    [Theory]
    [InlineData("- [urgent] X", true)]
    [InlineData("- [high]X", true)]
    [InlineData("- [ ] X", true)]
    [InlineData("- [high]  : details", true)]
    [InlineData("- [medium] X", false)]
    [InlineData("- note", false)]
    [InlineData("- [Hacker News](https://news.ycombinator.com) front page", false)]
    [InlineData("Read [this](https://example.org) - [urgent] or not.", false)]
    public void A_line_that_only_looks_like_a_topic_is_named_by_its_number(string line, bool refused) =>
        Assert.Equal(refused ? [NotATopic(2)] : [], InterestsInput.Check(_topic + "\n" + line).Problems);

    [Fact]
    public void At_most_five_such_lines_are_named() =>
        Assert.Equal(
            Enumerable.Range(2, 5).Select(NotATopic),
            InterestsInput.Check(_topic + string.Concat(Enumerable.Repeat("\n- [now] X", 7))).Problems);

    /// <summary>The rule is the save's alone: a list stored with such a line is read for ranking as it always was.</summary>
    [Fact]
    public void A_stored_list_with_such_a_line_is_parsed_as_before()
    {
        var with = InterestsParser.Parse(_topic + "\n- [urgent] Rust");

        Assert.Empty(with.Problems);
        Assert.Equal(InterestsParser.Parse(_topic).Topics, with.Topics);
    }

    [Fact]
    public void The_cap_counts_the_text_after_line_ends_are_normalized()
    {
        const string lead = "\r\n\r\n\r\n";
        var topic = "- [high] Foo: " + new string('a', InterestsInput.MaxChars - 3 - 14);
        var posted = lead + topic;
        Assert.True(posted.Length > InterestsInput.MaxChars);

        var check = InterestsInput.Check(posted);

        Assert.Empty(check.Problems);
        Assert.DoesNotContain('\r', check.Text);
        Assert.Equal(InterestsInput.MaxChars, check.Text.Length);
    }

    [Theory]
    [InlineData(1, "Not saved yet. One thing to fix:")]
    [InlineData(2, "Not saved yet. Two things to fix:")]
    [InlineData(9, "Not saved yet. Nine things to fix:")]
    [InlineData(10, "Not saved yet. 10 things to fix:")]
    public void The_title_spells_out_up_to_nine(int count, string expected) =>
        Assert.Equal(expected, InterestsInput.ProblemsTitle(count));
}
