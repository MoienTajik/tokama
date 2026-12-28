using Tokama.Features.Interests;
using Tokama.Shared.Interests;

namespace Tokama.Tests.Features.Interests;

public sealed class InterestsTemplateTests
{
    [Fact]
    public void The_starter_list_parses_clean_into_three_tabs()
    {
        Assert.Empty(InterestsInput.Check(InterestsTemplate.Text).Problems);
        Assert.True(InterestsLayout.TryRead(InterestsTemplate.Text, out var form));
        Assert.Equal(("", ""), (form.About, form.Skip));

        var parsed = InterestsParser.Parse(InterestsTemplate.Text);

        Assert.Equal(5, parsed.Topics.Count);
        Assert.Equal(["Home", "Running", "Cooking"], parsed.Groups.Select(g => g.Label));
    }

    [Fact]
    public void The_starter_list_has_no_stack_line_for_a_new_user_to_inherit() =>
        Assert.DoesNotContain("Production stack:", InterestsTemplate.Text, StringComparison.Ordinal);

    /// <summary>The most a reader can follow, each at the most its topics can hold.</summary>
    [Fact]
    public void The_list_from_twelve_full_tags_can_be_saved()
    {
        var tags = Enumerable.Range(1, 12)
            .Select(n => InterestsLayout.Tab($"Tag {n}", $"- [high] Topic {n}: " + new string('a', 1000 - 20)));

        var text = InterestsTemplate.For(tags);

        var check = InterestsInput.Check(text);
        Assert.Empty(check.Problems);
        Assert.Equal(12, InterestsParser.Parse(text).Groups.Count);
        Assert.True(InterestsLayout.TryRead(text, out var form));
        Assert.Equal(("", ""), (form.About, form.Skip));
    }

    [Fact]
    public void Tags_with_more_than_100_topics_together_are_taken_while_they_fit()
    {
        var tags = Enumerable.Range(1, 3).Select(t => InterestsLayout.Tab(
            $"Tag {t}", string.Join('\n', Enumerable.Range(1, 40).Select(n => $"- [low] T{t} {n}"))));

        var text = InterestsTemplate.For(tags);

        Assert.True(InterestsLayout.TryRead(text, out var form));
        Assert.Equal(["Tag 1", "Tag 2"], form.Tabs.Select(t => t.Label));
    }
}
