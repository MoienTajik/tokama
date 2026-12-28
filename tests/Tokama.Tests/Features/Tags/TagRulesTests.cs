using System.Text;
using Tokama.Features.Tags;

namespace Tokama.Tests.Features.Tags;

public sealed class TagRulesTests
{
    private const string _topics = "- [high] Orchards: what to prune\n- [low] Cider: only with a recipe";

    private static TagEntry Entry(
        string key = "garden", string label = "Garden", string description = "Growing things.", string topics = _topics,
        params string[] feeds) =>
        new(key, label, description, topics, feeds.Length > 0 ? feeds : [$"https://{key.Trim()}.example/feed"]);

    private static string[] Feeds(int count) => [.. Enumerable.Range(1, count).Select(i => $"https://a.example/{i}")];

    public static TheoryData<string, TagEntry, string> Broken => new()
    {
        { "key too short", Entry(key: "g"), "g: The key must be" },
        { "key with a capital", Entry(key: "Garden"), "The key must be" },
        { "key with a line break", Entry(key: "garden\n"), "The key must be" },
        { "no label", Entry(label: "  "), "garden: The label" },
        { "long label", Entry(label: new string('a', 41)), "The label" },
        { "label of two lines", Entry(label: "Gar\nden"), "The label" },
        { "label with NUL", Entry(label: "Gar\0den"), "The label" },
        { "no description", Entry(description: ""), "The description" },
        { "long description", Entry(description: new string('a', 161)), "The description" },
        { "long topics", Entry(topics: "- [high] A: " + new string('a', 1000)), "at most 1000 characters" },
        { "topics with NUL", Entry(topics: "- [high] A: b\0"), "not text" },
        { "a line that is no topic", Entry(topics: _topics + "\nand more"), "Each line of the starter topics" },
        { "a heading in the topics", Entry(topics: "### Fruit\n- [high] A: b"), "Each line of the starter topics" },
        { "a topic twice", Entry(topics: "- [high] A: b\n- [low] a: c"), "appears twice" },
        { "a vulnerability topic without a stack", Entry(topics: "- [high] Actively exploited vulnerabilities: x"), "needs to know what you use" },
        { "no feed", new TagEntry("garden", "Garden", "d", "", []), "A tag has 1 to 15 feeds, not 0." },
        { "16 feeds", Entry(feeds: Feeds(16)), "A tag has 1 to 15 feeds, not 16." },
        { "the same feed spelled twice", Entry(feeds: ["https://a.example/f", "https://A.EXAMPLE:443/f#top"]), "in the file twice" },
    };

    public static TheoryData<string, string> BadAddresses => new()
    {
        { "ftp://example.org/feed", "it must start with https://" },
        { "http://example.org/feed", "it must start with https://" },
        { "example.org/feed", "it must start with https://" },
        { " https://example.org/feed", "it must start with https://" },
        { "https://exa mple.org/feed", "it is not a web address" },
        { "https://127.0.0.1/feed", "not an IP address" },
        { "https://93.184.216.34/feed", "not an IP address" },
        { "https://0x5db8d822/feed", "not an IP address" },
        { "https://[2606:2800:220:1::1]/feed", "not an IP address" },
        { "https://localhost/feed", "not a public one" },
        { "https://intranet/feed", "not a public one" },
        { "https://printer.local/feed", "not a public one" },
        { "https://example.org./feed", "must not end with a dot" },
        { "https://example.org:8443/feed", "the usual port" },
        { "https://example.org:80/feed", "the usual port" },
        { "https://ada:pw@example.org/feed", "must not name a user" },
        { "https://example.org/feed?token=1", "“token” looks like a secret" },
        { "https://example.org/feed?a=1&API_KEY=2", "“API_KEY” looks like a secret" },
        { "https://example.org/feed?apiKey=2", "“apiKey” looks like a secret" },
        { "https://example.org/feed?access-token=2", "“access-token” looks like a secret" },
        { "https://example.org/feed?oauth", "“oauth” looks like a secret" },
        { "https://example.org/feed?client_secret=1", "“client_secret” looks like a secret" },
        { "https://example.org/feed?X-Amz-Signature=1", "“X-Amz-Signature” looks like a secret" },
        { "https://example.org/feed?sig=1", "“sig” looks like a secret" },
        { "https://example.org/feed?password=1", "“password” looks like a secret" },
        { "https://example.org/feed?%74oken=1", "“token” looks like a secret" },
    };

    [Theory]
    [InlineData("https://example.org/feed?keyword=ai")]
    [InlineData("https://example.org/feed?design=x&monkey=1")]
    [InlineData("https://example.org/feed?author=ada&passage=2&signal=3")]
    public void A_parameter_that_only_holds_such_a_word_is_fine(string address) =>
        Assert.Empty(TagRules.Check([Entry(feeds: address)]));

    [Theory]
    [InlineData(0x200B)] // zero width space
    [InlineData(0x202A)] // embeds a direction
    [InlineData(0x202E)] // turns the text around
    [InlineData(0x2069)] // ends an isolate
    [InlineData(0xFE0F)] // variation selector
    [InlineData(0x2066)] // isolate
    [InlineData(0x2028)] // line separator
    [InlineData(0xE000)] // private use
    [InlineData(0xE0041)] // a "tag" letter
    [InlineData(0xE0100)] // variation selector
    [InlineData(0x3164)] // a blank letter
    [InlineData(0x17B4)] // an inherent vowel nobody sees
    [InlineData(0x17B5)]
    public void A_character_a_reviewer_does_not_see_is_refused(int code)
    {
        var hidden = char.ConvertFromUtf32(code);
        var found = $"character U+{code:X4}.";

        Assert.Contains(TagRules.Check([Entry(label: $"Gar{hidden}den")]), p => p.Contains("The label", StringComparison.Ordinal) && p.EndsWith(found, StringComparison.Ordinal));
        Assert.Contains(TagRules.Check([Entry(description: $"Gro{hidden}wing.")]), p => p.Contains("The description", StringComparison.Ordinal) && p.EndsWith(found, StringComparison.Ordinal));
        Assert.Contains(TagRules.Check([Entry(topics: $"- [high] A: b{hidden}c")]), p => p.Contains("The starter topics", StringComparison.Ordinal) && p.EndsWith(found, StringComparison.Ordinal));
        foreach (var address in new[] { $"https://exam{hidden}ple.org/f", $"https://example.org/f{hidden}g", $"https://example.org/f?q={hidden}" })
        {
            Assert.Contains($"character U+{code:X4}: ", Assert.Single(TagRules.Check([Entry(feeds: address)])), StringComparison.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(Broken))]
    public void A_broken_rule_is_a_problem_that_names_the_tag(string rule, TagEntry entry, string says)
    {
        var problems = TagRules.Check([entry]);

        Assert.True(problems.Any(p => p.Contains(says, StringComparison.Ordinal)), $"{rule}: {string.Join(" | ", problems)}");
    }

    [Theory]
    [MemberData(nameof(BadAddresses))]
    public void An_address_the_file_must_not_name_is_refused_with_the_reason(string address, string why)
    {
        var problem = Assert.Single(TagRules.Check([Entry(feeds: address)]));

        Assert.StartsWith("garden: Tokama can’t take this address, ", problem, StringComparison.Ordinal);
        Assert.Contains(why, problem, StringComparison.Ordinal);
        Assert.EndsWith(": " + address, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_list_that_keeps_the_rules_is_cleaned_up()
    {
        var catalog = new TagCatalog(
        [
            Entry(label: "  .NET ", description: " x ", topics: "\r\n- [high] A: b\r\n- [low] C: d\r\n",
                feeds: ["https://Example.ORG:443/feed#top", "https://example.org/rss?format=xml&page=2"]),
            Entry(key: "bare", label: "Bare", topics: ""),
        ]);

        var tag = catalog.Tags[0];
        Assert.Equal(("garden", ".NET", "x", "- [high] A: b\n- [low] C: d"), (tag.Key, tag.Label, tag.Description, tag.Topics));
        Assert.Equal(["https://example.org/feed", "https://example.org/rss?format=xml&page=2"], tag.Feeds);
        Assert.Equal(["garden", "bare"], catalog.Tags.Select(t => t.Key));
    }

    [Fact]
    public void Keys_labels_topic_names_and_feeds_are_one_across_the_file()
    {
        var problems = TagRules.Check(
        [
            Entry(key: "fruit", label: "Fruit", topics: "- [med] Pears: x"),
            Entry(key: "one", label: "fruit", topics: "- [high] PEARS: y"),
            Entry(key: "two", label: "Trees", topics: "", feeds: "https://FRUIT.example/feed"),
            Entry(key: "two", label: "Other", topics: ""),
        ]);

        Assert.Equal(
            [
                "one: Another tag has this label.",
                "one: The tag fruit has a topic “PEARS” too.",
                "two: This feed is in the file twice, also in fruit: https://fruit.example/feed",
                "two: This key is in the file twice.",
            ],
            problems);
    }

    [Fact]
    public void The_file_holds_at_most_40_tags_and_topic_groups_do_not_limit_it()
    {
        var file = Enumerable.Range(1, 41).Select(i => Entry(key: $"tag-{i}", label: $"Tag {i}", topics: $"- [high] Topic {i}: x")).ToList();

        Assert.Empty(TagRules.Check([.. file.Take(40)]));
        Assert.Equal("There are 41 tags. The file holds at most 40.", Assert.Single(TagRules.Check(file)));
    }

    [Fact]
    public void A_list_that_breaks_a_rule_gives_no_catalog_and_names_the_rule()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new TagCatalog([Entry(feeds: "http://example.org/feed")]));

        Assert.Contains("garden: Tokama can’t take this address, it must start with https://: http://example.org/feed", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"tags":[{"key":"ab","label":"A","description":"d","topics":"","feeds":[],"extra":1}]}""")]
    [InlineData("""{"tags":[{"key":"ab","label":"A","description":"d","topics":""}]}""")]
    [InlineData("""{"tags":[{"key":"ab","key":"cd","label":"A","description":"d","topics":"","feeds":[]}]}""")]
    [InlineData("""{"tags":[{"key":"ab","label":null,"description":"d","topics":"","feeds":[]}]}""")]
    [InlineData("""{"tags":null}""")]
    [InlineData("""{"tags":[],}""")]
    [InlineData("""/* note */{"tags":[]}""")]
    [InlineData("""[[[[[[[[[[]]]]]]]]]]""")]
    [InlineData("not json")]
    [InlineData("null")]
    public void A_file_that_is_not_the_format_is_not_read(string json) =>
        Assert.StartsWith(
            "starter-tags.json is not in the format of the starter tags",
            Assert.Throws<InvalidOperationException>(() => TagFile.Read(Encoding.UTF8.GetBytes(json))).Message,
            StringComparison.Ordinal);

    [Theory]
    [InlineData("{\"tags\":[\n{\"key\":\"ab\" \"label\":\"A\"}]}", "line 2, at $.tags[0]")]
    [InlineData("{\"tags\":[\n{\"key\":\"ab\",\"label\":\"A\",\"topics\":\"\",\"feeds\":[]}\n]}", "line 2, at $.tags[0]")]
    public void A_file_that_is_not_read_says_where(string json, string where) =>
        Assert.EndsWith(
            where + ".",
            Assert.Throws<InvalidOperationException>(() => TagFile.Read(Encoding.UTF8.GetBytes(json))).Message,
            StringComparison.Ordinal);

    [Fact]
    public void A_byte_order_mark_is_not_part_of_the_file() => Assert.Empty(TagFile.Read("\uFEFF{\"tags\":[]}"u8));

    [Fact]
    public void A_null_in_a_list_is_a_problem()
    {
        var file = TagFile.Read("""{"tags":[null,{"key":"ab","label":"A","description":"d","topics":"","feeds":[null]}]}"""u8);

        Assert.Equal(["The list of tags has an empty entry.", "ab: Tokama can’t take this address, it must start with https://: (empty)"], TagRules.Check(file));
    }
}
