using System.Diagnostics;
using System.Text;
using Tokama.Features.Fetching.Pages;

namespace Tokama.Tests.Features.Fetching.Pages;

/// <summary>The main text of a page, on hand-written pages.</summary>
public sealed class PageTextTests
{
    [Theory]
    // The longest article, else main, else the page.
    [InlineData("<p>out</p><article><p>one</p></article><article><h1>No</h1><p>the long one</p></article><main><p>no</p></main>", "the long one")]
    [InlineData("<div><p>out</p></div><main><p>in main</p></main>", "in main")]
    [InlineData("<div>cookie banner</div><p>in <b>the</b> body</p><div>menu</div>", "in the body")]
    // What is left out, with all its content. A header counts only inside the article.
    [InlineData("<nav><p>menu</p></nav><header><p>head</p></header><p>a</p><aside><p>x</p></aside><footer><p>y</p></footer><form><p>z</p></form>", "a")]
    [InlineData("<article><header><p>Title block</p></header><p>body</p></article>", "Title block body")]
    [InlineData("<p>a</p><svg><svg/><p>drawn</p></svg><p>b</p>", "a b")]
    [InlineData("<svg><script/></svg><p>a</p>", "a")]
    [InlineData("<nav><svg><script/></svg></nav><p>a</p>", "a")]
    [InlineData("<p>a <a>link<svg><path/></svg></a> goes<button>x</button> on</p>", "a link goes on")]
    // Unclosed tags.
    [InlineData("<p>one<p>two<div>not this</div><ul><li>three<li>four</ul>tail", "one two three four")]
    [InlineData("<p>a</p><nav><p>never closed", "a")]
    // Scripts are never text, inside a paragraph or not.
    [InlineData("<p>a<script>var x = '<p>no</p>';</script><style>p{}</style></p><noscript><p>no</p></noscript>", "a")]
    [InlineData("<blockquote>q</blockquote><pre>List&lt;T&gt; &amp; more</pre>", "q List<T> & more")]
    public void The_text_is_that_of_the_paragraphs_of_the_main_part(string html, string expected)
    {
        var page = Read(html);

        Assert.Equal(expected, page.Text);
        Assert.False(page.Paywalled);
    }

    [Theory]
    [InlineData("""<script type="application/ld+json">{"isAccessibleForFree": false}</script><p>a</p>""", true)]
    [InlineData("""<p>a</p><footer><script type=" application/LD+JSON ">{"isAccessibleForFree":"False"}</script></footer>""", true)]
    [InlineData("""<script type="application/ld+json">{"isAccessibleForFree": true}</script><p>a</p>""", false)]
    [InlineData("""<script>x = {"isAccessibleForFree": false}</script><p>a</p>""", false)]
    public void A_page_that_says_it_is_not_free_is_paywalled(string html, bool paywalled) =>
        Assert.Equal(paywalled, Read(html).Paywalled);

    [Fact]
    public void The_text_is_cut_to_3000_characters()
    {
        var text = Read("<article><p>" + string.Concat(Enumerable.Repeat("word ", 5_000)) + "</p></article>").Text;

        Assert.InRange(text.Length, 2_000, PageText.MaxChars);
        Assert.EndsWith("…", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_charset_of_the_header_counts_before_that_of_the_page()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var body = Encoding.GetEncoding(1251).GetBytes("<meta charset=utf-8><p>Привет</p>");

        Assert.Equal("Привет", PageText.Read(body, "text/html; charset=\"windows-1251\"").Text);
    }

    [Theory]
    [InlineData("", "<", "")]
    [InlineData("""<meta charset="windows-1251">""", "<", "")]
    [InlineData("", "<div>", "")]
    [InlineData("", "<article><p>a", "")]
    [InlineData("", "</>", "")]
    [InlineData("<!--", "--!", "")]
    public void A_hostile_page_is_read_in_bounded_time_and_memory(string start, string repeated, string end)
    {
        var page = Encoding.ASCII.GetBytes(
            start + string.Concat(Enumerable.Repeat(repeated, (2 * 1024 * 1024 / repeated.Length) - 100)) + end);
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();

        var text = PageText.Read(page, "text/html").Text;

        Assert.InRange(text.Length, 0, PageText.MaxChars);
        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - allocated, 0, 800L * 1024 * 1024);
    }

    private static PageContent Read(string html) => PageText.Read(Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8");
}
