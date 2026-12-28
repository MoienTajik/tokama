using System.Diagnostics;
using System.Text;
using Tokama.Features.Feeds.Opml;

namespace Tokama.Tests.Features.Feeds;

public sealed class OpmlReaderTests
{
    private static OpmlReadResult Read(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return OpmlReader.Read(stream);
    }

    private static OpmlReadResult Read(string text) => Read(Encoding.UTF8.GetBytes(text));

    [Fact]
    public void Nested_categories_give_every_address_in_document_order()
    {
        var result = Read(FeedsHarness.FixtureBytes("nested.opml"));

        Assert.True(result.Readable);
        Assert.False(result.Truncated);
        Assert.Equal(
            ["https://deep.example/feed", "https://world.example/rss", "https://news.example/atom.xml", "https://top.example/index.xml"],
            result.Addresses);
    }

    [Theory]
    [InlineData("xxe.opml")]
    [InlineData("billion-laughs.opml")]
    public void A_document_type_is_refused_quickly(string fixture)
    {
        var clock = Stopwatch.StartNew();

        var result = Read(FeedsHarness.FixtureBytes(fixture));

        Assert.False(result.Readable);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"took {clock.Elapsed}");
    }

    [Theory]
    [InlineData("<html><body><outline xmlUrl=\"https://a.example/f\"/></body></html>")]
    [InlineData("<opml version=\"2.0\"><body><outline xmlUrl=\"https://a.example/f\"></body></opml>")]
    [InlineData("not xml")]
    [InlineData("")]
    public void A_file_that_is_not_opml_is_unreadable(string text) => Assert.False(Read(text).Readable);

    [Theory]
    [InlineData(500, false)]
    [InlineData(501, true)]
    public void Reading_stops_at_500_feeds(int outlines, bool truncated)
    {
        var addresses = Enumerable.Range(1, outlines).Select(i => $"https://f{i}.example/feed");

        var result = Read(FeedsHarness.Opml(addresses));

        Assert.True(result.Readable);
        Assert.Equal(truncated, result.Truncated);
        Assert.Equal(500, result.Addresses.Count);
        Assert.Equal("https://f500.example/feed", result.Addresses[^1]);
    }

    [Fact]
    public void Addresses_are_sorted_into_feeds_and_invalid_values()
    {
        var result = OpmlReader.Classify(
        [
            "https://Feeds.Example:443/a#top",
            "https://feeds.example/a",
            "javascript:alert(1)",
            "feed://old.example/rss",
            @"C:\Users\ada\local.xml",
            "http://127.0.0.1/rss",
            "https://x.example:8443/f",
            "<script>alert(1)</script>",
            "  https://b.example/rss  ",
        ]);

        Assert.Equal(["https://feeds.example/a", "https://b.example/rss"], result.Feeds);
        Assert.Equal(
            ["javascript:alert(1)", "feed://old.example/rss", @"C:\Users\ada\local.xml", "http://127.0.0.1/rss", "https://x.example:8443/f", "<script>alert(1)</script>"],
            result.Invalid);
    }
}
