using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Tokama.Features.Feeds.Discovery;

namespace Tokama.Tests.Features.Feeds;

/// <summary>What is read of a page that is not a feed, and what it may cost.</summary>
public sealed class HtmlFeedLinksTests
{
    private const string _link = "<link rel=\"alternate\" type=\"application/rss+xml\" title=\"Feed\" href=\"/feed.xml\">";

    private static readonly Uri _page = new("https://site.example/");

    private static IReadOnlyList<FeedCandidate> Find(string html) => HtmlFeedLinks.Find(Encoding.UTF8.GetBytes(html), _page);

    /// <summary>A page whose <paramref name="tail"/> starts at byte <paramref name="at"/>.</summary>
    private static string At(int at, string tail) => "<p>" + new string('x', at - 3) + tail;

    [Theory]
    [InlineData(3 * 512 * 1024, "", 1)] // 1.5 MiB
    [InlineData(HtmlFeedLinks.MaxParsedBytes, "", 0)]
    [InlineData(HtmlFeedLinks.MaxParsedBytes - 40, "", 0)] // the cut falls inside the tag
    [InlineData(HtmlFeedLinks.MaxParsedBytes - 12, "<b title=\"ééééé\">", 0)] // and inside a character of two bytes
    public void Only_the_first_2_MiB_of_a_page_are_read(int at, string before, int found) =>
        Assert.Equal(found, Find(At(at, before + _link)).Count);

    /// <summary>
    /// A DOM re-creates every unclosed <c>b</c> in every paragraph: this page of 17 KB would be 200,000 elements, and a
    /// longer one of the same shape runs the host out of memory.
    /// </summary>
    [Fact]
    public void Unclosed_formatting_tags_cost_no_more_than_their_text()
    {
        var html = new StringBuilder("<p>");
        for (var i = 0; i < 100; i++)
        {
            html.Append(CultureInfo.InvariantCulture, $"<b id={i}>");
        }

        html.Append("</p>").Insert(html.Length, "<p>x</p>", 2000).Append(_link);
        var bytes = Encoding.UTF8.GetBytes(html.ToString());
        var before = GC.GetAllocatedBytesForCurrentThread();

        var found = HtmlFeedLinks.Find(bytes, _page);

        Assert.Single(found);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 5 * 1024 * 1024);
    }

    /// <summary>
    /// The hostile shapes for a tree-building HTML parser, each filling what is read of a page: what a parse allocates stays near the size of the
    /// page. The worst is a page of only "&lt;", with one error object for each: 266 MiB for one read and 552 MiB for two, all
    /// short-lived. A DOM kept up to 373 MiB.
    /// </summary>
    [Theory]
    [InlineData("", "<br>")]
    [InlineData("", "<a>")]
    [InlineData("", "<", "", 400)]
    [InlineData("", "<link rel=alternate type=application/rss+xml href=a>")]
    [InlineData("<p><b id=1><b id=2></p>", "<p>x</p>")]
    [InlineData("<link href=\"", "a")]
    [InlineData("<", "a")]
    [InlineData("<link", " href=a")]
    [InlineData("<link", " a b c d e f g h i j")]
    // Non-ASCII text first and a charset last: the whole page is read twice.
    [InlineData("<title>é</title>", "<", "<meta charset=windows-1251>", 800)]
    public void A_hostile_page_costs_no_more_than_its_size_allows(string start, string unit, string end = "", int mib = 150)
    {
        var html = new StringBuilder(start);
        while (Encoding.UTF8.GetByteCount(start) + html.Length - start.Length + unit.Length + end.Length <= HtmlFeedLinks.MaxParsedBytes)
        {
            html.Append(unit);
        }

        html.Append(end);
        var bytes = Encoding.UTF8.GetBytes(html.ToString());
        var before = GC.GetAllocatedBytesForCurrentThread();

        HtmlFeedLinks.Find(bytes, _page);

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, mib * 1024L * 1024);
    }

    [Theory]
    [InlineData("<!-- {0} -->", 0)]
    [InlineData("<script>var a = '{0}';</script>", 0)]
    [InlineData("<style>{0}</style>", 0)]
    [InlineData("<title>{0}</title>", 0)]
    [InlineData("<textarea>{0}</textarea>", 0)]
    [InlineData("<template>{0}</template>", 0)]
    [InlineData("<script></script>{0}", 1)]
    [InlineData("<template></template>{0}", 1)]
    [InlineData("<body><noscript>{0}</noscript>", 1)]
    [InlineData("<svg><title/><style/><script/></svg>{0}", 1)]
    [InlineData("<svg/><title/>{0}", 0)] // outside a drawing the slash means nothing
    [InlineData("<svg></svg><title/>{0}", 0)]
    public void A_link_that_is_only_text_is_no_link(string around, int found) =>
        Assert.Equal(found, Find(string.Format(CultureInfo.InvariantCulture, around, _link)).Count);

    /// <summary>
    /// Both make the tokenizer call itself once for each repetition. Without the check the test process ends here.
    /// Code that the runtime has already optimized loops instead and reads the page to its end: then the link is found.
    /// </summary>
    [Theory]
    [InlineData("", "</>")]
    [InlineData("<!--", "--!")]
    public void Markup_that_would_overflow_the_stack_gives_no_links(string start, string unit)
    {
        var html = Encoding.UTF8.GetBytes(_link + start + new StringBuilder().Insert(0, unit, 600_000));
        IReadOnlyList<FeedCandidate>? found = null;
        var thread = new Thread(() => found = HtmlFeedLinks.Find(html, _page), 1024 * 1024);

        thread.Start();
        thread.Join();

        Assert.True(found is { Count: <= 1 });
    }

    /// <summary>On a stack that is nearly full the first broken piece stops the read, also in optimized code.</summary>
    [Theory]
    [InlineData("</>")]
    [InlineData("<!-- --!x -->")]
    public void Broken_markup_on_a_full_stack_gives_no_links(string broken)
    {
        var html = Encoding.UTF8.GetBytes(_link + broken);
        IReadOnlyList<FeedCandidate>? found = null;
        var thread = new Thread(() => found = FindOnFullStack(html), 512 * 1024);

        thread.Start();
        thread.Join();

        Assert.Empty(found!);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IReadOnlyList<FeedCandidate> FindOnFullStack(byte[] html)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            return HtmlFeedLinks.Find(html, _page);
        }

        var found = FindOnFullStack(html);
        GC.KeepAlive(html); // not a tail call, so optimized code recurses too
        return found;
    }

    /// <summary>Every link is resolved against the base address: 60,000 characters took 20 seconds.</summary>
    [Fact]
    public void A_base_address_too_long_to_be_one_is_not_used()
    {
        var html = new StringBuilder("<base href=\"/");
        html.Insert(html.Length, "%zz ", 15_000).Append("/\">"); // a directory, so links resolve under it
        html.Insert(html.Length, "<link rel=alternate type=application/rss+xml href=a>", 38_000);
        var watch = Stopwatch.StartNew();

        var found = Find(html.ToString());

        Assert.Equal(new Uri("https://site.example/a"), Assert.Single(found).Url);
        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void The_first_base_address_wins()
    {
        var found = Find("<base href=/first/><base href=/second/>" + _link.Replace("/feed.xml", "feed.xml", StringComparison.Ordinal));

        Assert.Equal(new Uri("https://site.example/first/feed.xml"), Assert.Single(found).Url);
    }

    /// <summary>Text that is not ASCII before the charset makes the page be read a second time.</summary>
    [Theory]
    [InlineData(1251, "<title>Новости дня</title><meta charset=\"windows-1251\">", "Новости")]
    [InlineData(28591, "<!-- é --><meta http-equiv=\"Content-Type\" content=\"text/html; charset=iso-8859-1\">", "Café")]
    public void A_charset_after_other_text_still_counts(int codePage, string head, string title)
    {
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(codePage) ?? Encoding.GetEncoding(codePage);
        var html = encoding.GetBytes(head + _link.Replace("Feed", title, StringComparison.Ordinal));

        Assert.Equal(title, Assert.Single(HtmlFeedLinks.Find(html, _page)).Title);
    }

    [Theory]
    [InlineData("<meta charset=\"iso-8859-1\">")]
    [InlineData("<meta http-equiv=\"Content-Type\" content=\"text/html; charset=iso-8859-1\">")]
    public void A_title_is_read_in_the_encoding_the_page_names(string meta)
    {
        var html = Encoding.Latin1.GetBytes(meta + _link.Replace("Feed", "Café", StringComparison.Ordinal));

        Assert.Equal("Café", Assert.Single(HtmlFeedLinks.Find(html, _page)).Title);
    }
}
