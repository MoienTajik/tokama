using System.Security.Cryptography;
using System.Text;
using Tokama.Features.Fetching;
using Tokama.Shared.Feeds;

namespace Tokama.Tests.Features.Fetching;

public sealed class ItemMapperTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private static ParsedEntry Entry(
        string? id = "g", string? link = "https://e.example/a", string title = "T", DateTimeOffset? published = null,
        string? contentHtml = null, string? contentText = null, string? summaryHtml = null, string? summaryText = null, string? author = null,
        DateTimeOffset? updated = null) =>
        new(id, link is null ? null : new Uri(link), title, author, contentHtml, contentText, summaryHtml, summaryText, published, updated);

    private static IReadOnlyList<NewItem> Map(params ParsedEntry[] entries) =>
        ItemMapper.Map(new ParsedFeed(FeedFormat.Rss20, "F", null, entries), _now);

    private static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    [Theory]
    [InlineData("a", 5_000, 5_000, false)] // Latin text is not touched
    [InlineData("\u044F", 4_000, 4_000, false)] // exactly 8,000 bytes
    [InlineData("\u044F", 4_001, 3_998, true)]
    [InlineData("\u4E2D", 5_000, 2_665, true)] // more than the 1,500 characters a digest sends
    [InlineData("\U0001F600", 5_000, 1_999, true)] // never half a character
    public void A_text_is_stored_with_at_most_8000_bytes(string character, int written, int kept, bool cut)
    {
        var text = Map(Entry(contentText: string.Concat(Enumerable.Repeat(character, written)))).Single().Text;

        Assert.Equal(string.Concat(Enumerable.Repeat(character, kept)) + (cut ? "…" : ""), text);
        Assert.InRange(Encoding.UTF8.GetByteCount(text), 1, 8_000);
    }

    [Theory]
    [InlineData(null, 0, "2026-12-21T12:00:00Z")] // no date: the first-seen time
    [InlineData(59, 0, "2026-12-21T12:59:00Z")] // up to an hour ahead is kept
    [InlineData(61, 0, "2026-12-21T12:00:00Z")] // more than an hour ahead is the first-seen time
    public void Dates_come_from_the_entry_unless_missing_or_in_the_future(int? minutesAhead, int _, string expected)
    {
        var published = minutesAhead is { } m ? _now.AddMinutes(m) : (DateTimeOffset?)null;

        Assert.Equal(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Map(Entry(published: published)).Single().PublishedAt);
    }

    [Fact]
    public void A_date_with_an_offset_is_stored_as_UTC()
    {
        var item = Map(Entry(published: new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.FromHours(2)))).Single();

        Assert.Equal(TimeSpan.Zero, item.PublishedAt.Offset);
        Assert.Equal(new DateTimeOffset(2026, 12, 21, 8, 0, 0, TimeSpan.Zero), item.PublishedAt);
    }

    [Fact]
    public void Updated_stands_in_for_a_missing_published_date() =>
        Assert.Equal(_now.AddDays(-1), Map(Entry(updated: _now.AddDays(-1))).Single().PublishedAt);

    [Fact]
    public void The_guid_is_the_id_then_the_link_then_a_hash_that_does_not_depend_on_the_clock()
    {
        Assert.Equal("the-id", Map(Entry(id: "  the-id ")).Single().Guid);
        Assert.Equal("https://e.example/a", Map(Entry(id: null)).Single().Guid);
        Assert.Equal("https://e.example/a", Map(Entry(id: "  ")).Single().Guid);

        var undated = Entry(id: null, link: null, title: "Hello");
        var first = ItemMapper.Map(new ParsedFeed(FeedFormat.Rss20, null, null, [undated]), _now).Single().Guid;
        var later = ItemMapper.Map(new ParsedFeed(FeedFormat.Rss20, null, null, [undated]), _now.AddDays(3)).Single().Guid;
        Assert.Equal(first, later);
        Assert.Equal(Sha("Hello\n"), first);

        var dated = Entry(id: null, link: null, title: "Hello", published: new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        Assert.Equal(Sha("Hello\n2026-01-02T03:04:05.0000000Z"), Map(dated).Single().Guid);
    }

    [Fact]
    public void A_guid_over_500_characters_is_stored_as_its_hash()
    {
        var at = new string('g', 500);
        var over = new string('g', 501);

        Assert.Equal(at, Map(Entry(id: at)).Single().Guid);
        Assert.Equal(Sha(over), Map(Entry(id: over)).Single().Guid);
        Assert.Equal(64, Map(Entry(id: over)).Single().Guid.Length);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://e.example/a")]
    [InlineData("mailto:a@e.example")]
    [InlineData("https://user:pw@e.example/a")]
    public void Links_that_are_not_plain_web_addresses_give_no_url(string link)
    {
        var item = Map(Entry(link: link)).Single();

        Assert.Null(item.Url);
        Assert.Null(item.CanonicalUrl);
    }

    [Fact]
    public void A_url_over_2048_characters_gives_no_url() =>
        Assert.Null(Map(Entry(link: "https://e.example/" + new string('a', 2040))).Single().Url);

    [Fact]
    public void Titles_authors_and_text_are_cut_and_content_beats_summary()
    {
        var entry = Entry(
            title: new string('t', 300), author: "Ann", contentHtml: "<p>Body <b>text</b></p>", summaryHtml: "<p>Summary</p>");
        var item = Map(entry).Single();

        Assert.Equal("Body text", item.Text);
        Assert.Equal("Ann", item.Author);
        Assert.Equal(300, item.Title.Length);

        Assert.Equal("Summary", Map(Entry(summaryHtml: "<p>Summary</p>")).Single().Text);
        Assert.Equal("a literal <T> survives", Map(Entry(contentText: "a literal <T> survives")).Single().Text);
        var longText = Map(Entry(contentHtml: string.Join(' ', Enumerable.Repeat("word", 20_000)))).Single().Text;
        Assert.True(longText.Length <= 5_000);
        Assert.EndsWith("…", longText, StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_guid_twice_gives_the_first_entry()
    {
        var items = Map(Entry(id: "same", title: "first"), Entry(id: "same", title: "second"), Entry(id: "other", title: "third"));

        Assert.Equal(["first", "third"], items.Select(i => i.Title));
    }

    [Fact]
    public void At_most_200_items_are_kept_the_newest_dated_first_and_undated_ones_in_document_order()
    {
        var dated = Enumerable.Range(0, 300).Select(i => Entry(id: $"d{i}", published: _now.AddMinutes(-i))).ToArray();
        Assert.Equal(Enumerable.Range(0, 200).Select(i => $"d{i}"), Map(dated.Reverse().ToArray()).Select(i => i.Guid));

        var undated = Enumerable.Range(0, 300).Select(i => Entry(id: $"u{i}")).ToArray();
        Assert.Equal(Enumerable.Range(0, 200).Select(i => $"u{i}"), Map(undated).Select(i => i.Guid));
    }

    [Fact]
    public void An_entry_with_no_title_text_or_link_is_skipped() =>
        Assert.Empty(Map(Entry(title: "", link: null)));

    [Fact]
    public void The_content_hash_ignores_case_and_spacing_of_the_title_but_not_the_text()
    {
        var a = Map(Entry(title: "Hello  World", contentText: "same")).Single().ContentHash;
        var b = Map(Entry(title: "hello world", contentText: "same")).Single().ContentHash;
        var c = Map(Entry(title: "hello world", contentText: "different")).Single().ContentHash;

        Assert.Equal(32, a.Length);
        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
    }

    [Fact]
    public void Every_string_is_free_of_nul_and_broken_surrogates()
    {
        var item = Map(Entry(id: "a\0b", title: "t\ud800x", author: "au\0", contentText: "x\udc00y")).Single();

        Assert.Equal("ab", item.Guid);
        Assert.Equal("t\uFFFDx", item.Title);
        Assert.Equal("au", item.Author);
        Assert.Equal("x\uFFFDy", item.Text);
    }
}
