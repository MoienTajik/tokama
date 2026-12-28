using System.Text;
using Tokama.Features.Interests;
using Tokama.Shared.Interests;

namespace Tokama.Tests.Features.Interests;

/// <summary>Which texts the form may open. A wrong "yes" loses lines at the next save.</summary>
public sealed class InterestsLayoutTests
{
    private const string _canonical =
        "## Who I am (context for ranking)\nI run.\n\nAnd I cook.\nProduction stack: iPhone, Windows 11\n\n"
        + "## Topics\n\n### Home\n- [high] Tides: x\n- [med] Bread\n\n### Code\n- [low] Gates: y\n\n"
        + "## Skip or downrank\n- gift guides\n- sales\n\n"
        + "## What makes an item worth reading\nReal numbers.\n\n"
        + "## Digest preferences\nShort.\n";

    private const string _empty =
        "## Who I am (context for ranking)\n\n## Topics\n\n## Skip or downrank\n\n## What makes an item worth reading\n\n## Digest preferences\n";

    private static string With(string old, string @new)
    {
        Assert.Contains(old, _canonical, StringComparison.Ordinal);
        return _canonical.Replace(old, @new, StringComparison.Ordinal);
    }

    private static string Many(int tabs, int topics) => InterestsLayout.Write(new(
        "", "", [.. Enumerable.Range(0, tabs).Select(t => new InterestsTab($"Tab {t}",
            [.. Enumerable.Range(0, topics).Where(n => n % tabs == t).Select(n => new InterestsTopicRow($"Topic {n}", "med", ""))]))],
        "", "", ""));

    public static TheoryData<string, string> Opens() => new()
    {
        { "all parts", _canonical },
        { "nothing in it", _empty },
        { "12 tabs", Many(12, 12) },
        { "100 topics", Many(2, 100) },
        { "CRLF", _canonical.Replace("\n", "\r\n", StringComparison.Ordinal) },
        { "empty lines at the end", _canonical + "\n\n\n" },
        { "no line end", _canonical.TrimEnd('\n') },
        { "details with a colon", With("Tides: x", "Tides: heat pumps: real bills") },
        { "a tab called C#", With("### Code", "### C#") },
        { "a tab without a topic", With("### Code\n- [low] Gates: y\n", "### Code\n") },
        { "the starter list", InterestsTemplate.Text },
        { "the list from tags", InterestsTemplate.For([InterestsLayout.Tab("Sea", "- [medium] Tides.: x")]) },
    };

    [Theory]
    [MemberData(nameof(Opens))]
    public void A_list_the_form_can_show_is_written_back_identical(string name, string text)
    {
        Assert.True(InterestsLayout.TryRead(text, out var document), name);
        Assert.Equal(InterestsLayout.Normalize(text), InterestsLayout.Write(document));
    }

    public static TheoryData<string, string> StaysText() => new()
    {
        { "an empty line on top", "\n" + _canonical },
        { "a comment on top", "<!-- mine -->\n" + _canonical },
        { "[medium]", With("[med]", "[medium]") },
        { "a full stop after a name", With("- [med] Bread", "- [med] Bread.") },
        { "two spaces after ]", With("] Tides", "]  Tides") },
        { "a space at a line end", With("Real numbers.", "Real numbers. ") },
        { "a tab character before -", With("- [med]", "\t- [med]") },
        { "a tab character after ]", With("] Bread", "]\tBread") },
        { "a note between topics", With("- [med] Bread", "a note\n- [med] Bread") },
        { "a note under the topics", With("Gates: y\n", "Gates: y\nand more\n") },
        { "an empty line between topics", With("- [med] Bread", "\n- [med] Bread") },
        { "no space after the colon", With("Tides: x", "Tides:x") },
        { "a colon and nothing", With("Tides: x", "Tides:") },
        { "a topic above the first tab", With("### Home", "- [high] Loose: x\n### Home") },
        { "a fourth-level heading", With("### Home", "#### Home") },
        { "a closing #", With("### Home", "### Home ##") },
        { "the same tab twice", With("### Code", "### home") },
        { "an extra section", With("## Digest preferences", "## Notes\nx\n\n## Digest preferences") },
        { "a missing title", With("## Skip or downrank\n", "") },
        { "a repeated title", With("## Digest preferences", "## Digest preferences\n## Digest preferences") },
        { "a heading in a box", With("Real numbers.", "# Real numbers") },
        { "a topic in a box", With("Real numbers.", "- [low] Real numbers") },
        { "products as a bullet", With("Production stack:", "- Production stack:") },
        { "no products", With(" iPhone, Windows 11", "") },
        { "products with a second sentence", With("Windows 11", "Windows 11. And more") },
        { "a line after the products", With("Windows 11\n", "Windows 11\nmore\n") },
        { "13 tabs", Many(13, 13) },
        { "101 topics", Many(2, 101) },
        { "a topic that is read as the products", With("- [med] Bread", "- [med] Production stack: iPhone") },
        { "written by hand", "# My list\n<!-- how to -->\n\n## Current priorities\n- ship\n\n## Topics: what I want surfaced\n\n### High priority\n- [high] Tides.\n- [medium] Bread\n\t- [low] Gates \n  a note\nNames: a, b\n\n\n" },
    };

    [Theory]
    [MemberData(nameof(StaysText))]
    public void Anything_else_stays_text(string name, string text) => Assert.False(InterestsLayout.TryRead(text, out _), name);

    public static TheoryData<string, string, string, string?> FieldCases()
    {
        const string tabName = "Home";
        var cases = new TheoryData<string, string, string, string?>
        {
            { "tab-1", "", "x", "Give this tab a name." },
            { "tab-1", "\u200B", "x", "Give this tab a name." },
            { "tab-1", new string('a', 41), "x", "A tab name can have at most 40 characters." },
            { "tab-1", "Production stack: x", "x", "Leave out “Production stack:”. Products go under “Products you use”." },
            { "tab-1", "Home ##", "x", "Tokama would read this name as “Home”. Use that, or reword it." },
            { "tab-1-topic-1", tabName, "", "Give this topic a name." },
            { "tab-1-topic-1", tabName, "...", "Give this topic a name." },
            { "tab-1-topic-1", tabName, "a: b", "A topic name can’t have a colon. Put the rest in “What you want from it”." },
            { "tab-1-topic-1", tabName, "Tides.", "Tokama would read this name as “Tides”. Use that, or reword it." },
        };
        return cases;
    }

    [Theory]
    [MemberData(nameof(FieldCases))]
    public void A_name_the_parser_would_change_is_an_error_on_its_field(string field, string tab, string name, string? error)
    {
        var document = new InterestsDocument("", "", [new(tab, [new(name, "med", "d")])], "", "", "");

        Assert.Equal(error, InterestsFields.Errors(document).GetValueOrDefault(field));
    }

    [Theory]
    [InlineData("about", "a\n## b", "One line here starts like a heading or a topic. Reword that line.")]
    [InlineData("skip", "- [high] b", "One line here starts like a heading or a topic. Reword that line.")]
    [InlineData("worth-reading", "see Production stack: x", "Leave out “Production stack:”. Products go under “Products you use”.")]
    [InlineData("preferences", "#\tb", "One line here starts like a heading or a topic. Reword that line.")]
    [InlineData("tab-1-topic-1-details", "Production stack: x", "Leave out “Production stack:”. Products go under “Products you use”.")]
    [InlineData("stack", "iPhone. Windows", "List the products with commas, without full stops.")]
    [InlineData("stack", "Production stack: x", "Leave out “Production stack:”. Products go under “Products you use”.")]
    public void A_text_that_would_change_the_layout_is_an_error_on_its_field(string field, string value, string error)
    {
        string At(string key) => key == field ? value : "";
        var document = new InterestsDocument(
            At("about"), At("stack"), [new("Home", [new("Tides", "med", At("tab-1-topic-1-details"))])],
            At("skip"), At("worth-reading"), At("preferences"));

        Assert.Equal(new KeyValuePair<string, string>(field, error), Assert.Single(InterestsFields.Errors(document)));
    }

    [Theory]
    [InlineData("Production stack")]
    [InlineData("Our Production stack")]
    public void A_topic_that_would_be_read_as_the_products_is_refused(string name)
    {
        var document = new InterestsDocument("", "", [new("Home", [new(name, "med", "iPhone")])], "", "", "");

        Assert.Equal(
            "Leave out “Production stack:”. Products go under “Products you use”.",
            InterestsFields.Errors(document).GetValueOrDefault("tab-1-topic-1"));
    }

    /// <summary>A post of a few dozen KB must not cost a second of the one processor.</summary>
    [Fact]
    public void Many_names_that_appear_twice_are_read_once()
    {
        var document = new InterestsDocument("", "",
            [new("Home", [.. Enumerable.Range(0, 1000).Select(n => new InterestsTopicRow($"T{n % 500}", "med", ""))])],
            "", "", "");
        var text = InterestsLayout.Write(document);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var (errors, _) = InterestsFields.Check(document, text);

        Assert.Equal(1000, errors.Count);
        // Reading every name again for each of the 500 took hundreds of megabytes.
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 50_000_000);
    }

    /// <summary>What only a save asks for, and the parser's problems, each on its field.</summary>
    [Fact]
    public void A_save_marks_everything_at_once()
    {
        var document = new InterestsDocument("", "",
            [
                new("Home", [new("Actively exploited vulnerabilities", "high", ""), new("Tides", "med", "")]),
                new("home", [new("tides", "low", "")]),
                new("Empty", [new("", "med", "")]),
            ],
            "", "", "");

        var (errors, problems) = InterestsFields.Check(document, InterestsLayout.Write(document));

        Assert.Empty(problems);
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["tab-2"] = "You already have a tab called “Home”.",
                ["tab-3"] = "Add a topic to this tab, or remove the tab.",
                ["tab-1-topic-2"] = "Topic “Tides” appears twice. Keep one.",
                ["tab-2-topic-1"] = "Topic “Tides” appears twice. Keep one.",
                ["stack"] = "“Actively exploited vulnerabilities” needs to know what you use. List your products here, for example: iPhone, Windows 11.",
            }.OrderBy(e => e.Key),
            errors.OrderBy(e => e.Key));

        var nothing = new InterestsDocument("", "", [], "", "", "");
        Assert.Equal(["Add at least one topic."], InterestsFields.Check(nothing, InterestsLayout.Write(nothing)).Problems);
    }

    /// <summary>
    /// Whatever is typed into the fields, either a field says no or the text gives back the same form, with the parser
    /// reading the same names. The seed is fixed.
    /// </summary>
    [Fact]
    public void Every_form_without_an_error_comes_back_the_same()
    {
        string[] pieces = ["a", "b", " ", ":", "#", "### x", "- [high] y", ". ", ".", "\t", "\r", "\n", "\u200B", "Production stack:", "Production stack", "🙂", "[", "]"];
        var random = new Random(88);
        string Value()
        {
            var value = new StringBuilder();
            for (var i = random.Next(0, 4); i > 0; i--)
            {
                value.Append(pieces[random.Next(random.Next(4) == 0 ? pieces.Length : 2)]);
            }

            return value.ToString();
        }

        var accepted = 0;
        for (var i = 0; i < 20_000; i++)
        {
            var document = InterestsFields.Clean(new(Value(), Value(),
                [.. Enumerable.Range(0, random.Next(3)).Select(_ => new InterestsTab(Value(),
                    [.. Enumerable.Range(0, random.Next(3)).Select(_ => new InterestsTopicRow(Value(), "high", Value()))]))],
                Value(), Value(), Value()));
            if (InterestsFields.Errors(document).Count > 0)
            {
                continue;
            }

            accepted++;
            var text = InterestsLayout.Write(document);
            var written = document with { Tabs = [.. document.Tabs.Select(t => t with { Topics = [.. t.Topics.Where(r => !r.IsBlank)] })] };
            Assert.True(InterestsLayout.TryRead(text, out var read) && InterestsLayout.Same(read, written), text);
            var parsed = InterestsParser.Parse(text);
            Assert.Equal(written.Tabs.SelectMany(t => t.Topics).Select(r => (r.Name, r.Weight)), parsed.Topics.Select(t => (t.Name, t.Weight)));
            Assert.Equal(written.Tabs.Where(t => t.Topics.Count > 0).Select(t => t.Label), parsed.Groups.Select(g => g.Label));
            // The products are those of their own field, whatever the topics say.
            Assert.Equal(InterestsParser.Parse($"Production stack: {written.Stack}").StackTerms, parsed.StackTerms);
        }

        Assert.InRange(accepted, 2_000, 20_000);
    }
}
