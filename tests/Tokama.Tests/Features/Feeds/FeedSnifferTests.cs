using System.Diagnostics;
using System.Text;
using Tokama.Features.Feeds.Discovery;

namespace Tokama.Tests.Features.Feeds;

public sealed class FeedSnifferTests
{
    private static readonly Uri _feedUrl = new("https://example.com/feed");

    private static SniffResult Sniff(string text) => FeedSniffer.Sniff(Encoding.UTF8.GetBytes(text), _feedUrl);

    private static SniffResult SniffFixture(string name) => FeedSniffer.Sniff(FeedsHarness.FixtureBytes(name), _feedUrl);

    [Theory]
    [InlineData("rss2.xml", "Rss", "Slow Miles", "https://slowmiles.example/")]
    [InlineData("rss091-doctype.xml", "Rss", "Old Loaf Diaries", "https://oldloaf.example/")]
    [InlineData("rdf.xml", "Rdf", "Paper Trail", "https://paper.example/")]
    [InlineData("atom.xml", "Atom", "Kitchen Bench", "https://example.com/home/")]
    [InlineData("jsonfeed11.json", "Json", "Trail Post", "https://trailpost.example/")]
    public void A_feed_is_recognised_with_its_title_and_site(string fixture, string kind, string title, string site)
    {
        var result = SniffFixture(fixture);

        Assert.Equal(kind, result.Kind.ToString());
        Assert.Equal(title, result.Title);
        Assert.Equal(site, result.SiteUrl);
    }

    [Theory]
    [InlineData("html-as-xml.html")]
    [InlineData("page-no-links.html")]
    public void A_page_is_not_a_feed_whatever_it_is_served_as(string fixture) =>
        Assert.Equal(FeedKind.None, SniffFixture(fixture).Kind);

    [Theory]
    [InlineData("<feed><title>x</title></feed>")]
    [InlineData("<rss xmlns=\"http://example.com/other\" version=\"2.0\"><channel><title>x</title></channel></rss>")]
    [InlineData("{\"title\":\"x\",\"items\":[]}")]
    [InlineData("{\"version\":\"https://evil.example/jsonfeed.org/version/1\",\"title\":\"x\"}")]
    [InlineData("[1,2,3]")]
    [InlineData("not a feed at all")]
    [InlineData("")]
    [InlineData("<rss><channel>")]
    public void Anything_else_is_not_a_feed(string text) => Assert.Equal(FeedKind.None, Sniff(text).Kind);

    [Fact]
    public void A_byte_order_mark_and_leading_space_are_skipped()
    {
        var body = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("\n  " + FeedsHarness.Fixture("rss2.xml").Trim())).ToArray();

        Assert.Equal(FeedKind.Rss, FeedSniffer.Sniff(body, _feedUrl).Kind);
    }

    [Fact]
    public void An_external_entity_is_never_read()
    {
        var result = SniffFixture("xxe-rss.xml");

        Assert.DoesNotContain("root:", result.Title ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public void A_billion_laughs_document_is_refused_quickly()
    {
        var clock = Stopwatch.StartNew();

        var result = SniffFixture("billion-laughs.xml");

        Assert.Equal(FeedKind.None, result.Kind);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"took {clock.Elapsed}");
    }

    [Fact]
    public void A_title_loses_control_and_format_characters()
    {
        var result = Sniff("<rss version=\"2.0\"><channel><title>Good\u202E News&#x9;&#xA;today</title><link>https://a.example/</link></channel></rss>");

        Assert.Equal("Good News today", result.Title);
    }

    [Fact]
    public void A_long_title_is_cut_to_300_code_points()
    {
        var result = Sniff($"<rss version=\"2.0\"><channel><title>{new string('a', 1000)}</title></channel></rss>");

        Assert.Equal(300, result.Title!.Length);
        Assert.EndsWith("…", result.Title, StringComparison.Ordinal);
    }

    [Fact]
    public void A_json_title_with_a_nul_character_is_cleaned()
    {
        var result = Sniff("{\"version\":\"https://jsonfeed.org/version/1.1\",\"title\":\"A\\u0000B\"}");

        Assert.Equal("AB", result.Title);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("ftp://x.example/")]
    public void A_site_link_that_is_not_a_web_address_is_dropped(string link)
    {
        var result = Sniff($"<rss version=\"2.0\"><channel><title>T</title><link>{link}</link></channel></rss>");

        Assert.Equal(FeedKind.Rss, result.Kind);
        Assert.Null(result.SiteUrl);
    }

    [Fact]
    public void The_channel_link_is_not_an_atom_link()
    {
        // fixture rss2.xml puts an atom:link before the channel's link
        Assert.Equal("https://slowmiles.example/", SniffFixture("rss2.xml").SiteUrl);
    }

    // Every child uses a prefix declared outside the title. Reading the title must not cost the address length for each.
    [Fact]
    public void A_title_with_many_children_of_a_long_namespace_address_is_read_quickly()
    {
        var feed = $"<rss version=\"2.0\" xmlns:p=\"urn:{new string('u', 400_000)}\"><channel><title>T{string.Concat(Enumerable.Repeat("<p:a/>", 40_000))}</title></channel></rss>";
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var result = Sniff(feed);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), watch.Elapsed.ToString());
        Assert.Equal("T", result.Title);
    }
}
