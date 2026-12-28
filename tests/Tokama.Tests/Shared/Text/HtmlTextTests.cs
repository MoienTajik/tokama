using Tokama.Shared.Text;

namespace Tokama.Tests.Shared.Text;

public sealed class HtmlTextTests
{
    public static TheoryData<string?, int, string> CleanCases() => new()
    {
        { "a\u202Eb\u0007c\u200Bd\r\ne\tf", 100, "abcd e f" },
        { new string('w', 500), 200, new string('w', 199) + "…" },
        { string.Concat(Enumerable.Repeat("word ", 200)), 400, string.Join(' ', Enumerable.Repeat("word", 79)) + "…" },
        { string.Concat(Enumerable.Repeat("Alpha beta, gamma; delta. ", 3)), 30, "Alpha beta, gamma; delta…" },
        { "x\u001Cy\u001Fz", 10, "x y z" },
        { "  lots   of\n\nspace  ", 100, "lots of space" },
        { null, 10, "" },
        { string.Concat(Enumerable.Repeat("😀", 6)), 10, string.Concat(Enumerable.Repeat("😀", 6)) },
        { string.Concat(Enumerable.Repeat("😀", 50)), 10, string.Concat(Enumerable.Repeat("😀", 9)) + "…" },
    };

    [Theory]
    [MemberData(nameof(CleanCases))]
    public void CleanText_drops_control_characters_joins_space_and_cuts_at_the_limit(string? input, int limit, string expected) =>
        Assert.Equal(expected, HtmlText.CleanText(input, limit));

    [Fact]
    public void CleanText_keeps_a_broken_surrogate_and_counts_it_as_one_character()
    {
        var text = "ab\ud800cd";
        Assert.Equal(text, HtmlText.CleanText(text, 10));
        Assert.Equal(5, PlainText.Length(text));
    }

    public static TheoryData<string?, int, string> HtmlCases()
    {
        var words = string.Join(' ', Enumerable.Repeat("word", 300));
        return new()
        {
            { "<p>Hello <b>world</b></p><script>alert(1)</script><p>Second   para &amp; more.</p>", 100, "Hello world Second para & more." },
            { "<p>" + string.Concat(Enumerable.Repeat("word ", 300)) + "</p>", 600, HtmlText.CleanText(words, 600) },
            { null, 100, "" },
            { "<STYLE>p{}</STYLE>Text", 100, "Text" },
            { "<script>if (a<b && c>d) x()</script>ok", 100, "ok" },
            { "x < y and y > z", 100, "x < y and y > z" },
            { "a<!-- <b>x</b> -->b", 100, "ab" },
            { "<a title=\"1>2\">link</a>", 100, "link" },
            { "<a title='1>2' href=x>link</a>", 100, "link" },
            { "Tom&#8217;s &amp; Jerry&nbsp;Show", 100, "Tom’s & Jerry Show" },
            { "a&#0;b", 100, "ab" },
            { "line<br/>break", 100, "line break" },
            { "text <b", 100, "text <b" },
            { "<p>one</p><p>two", 100, "one two" },
            { "<?xml version=\"1.0\"?><!DOCTYPE x>t", 100, "t" },
            { "<script>never closed", 100, "" },
            { "a <3 b", 100, "a <3 b" },
        };
    }

    [Theory]
    [MemberData(nameof(HtmlCases))]
    public void HtmlToText_drops_tags_and_scripts_and_decodes_entities(string? input, int limit, string expected) =>
        Assert.Equal(expected, HtmlText.HtmlToText(input, limit));

    [Fact]
    public void HtmlToText_cuts_like_CleanText()
    {
        var withFormatChar = "<b>Ann</b>\u202E" + new string('x', 200);
        var result = HtmlText.HtmlToText(withFormatChar, 100);
        Assert.StartsWith("Ann", result, StringComparison.Ordinal);
        Assert.True(PlainText.Length(result) <= 100);
        Assert.True(PlainText.Length(HtmlText.HtmlToText(new string('y', 500), 100)) <= 100);
    }

    [Fact]
    public void HtmlToText_runs_in_linear_time_on_hostile_markup()
    {
        // Each of these made a naive scanner rescan the rest of the input for every '<'.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        HtmlText.HtmlToText(string.Concat(Enumerable.Repeat("<a x=\"", 200_000)), 100);
        HtmlText.HtmlToText(string.Concat(Enumerable.Repeat("<a<a<a ", 200_000)) + ">", 100);
        HtmlText.HtmlToText(string.Concat(Enumerable.Repeat("<!-- ", 200_000)), 100);
        HtmlText.HtmlToText(string.Concat(Enumerable.Repeat("<b>", 500_000)), 100);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
    }

    // A later '>' keeps a "no '>' follows" shortcut from firing, so each unclosed construct has to be dealt with on its own.
    [Theory]
    [InlineData("<!--", "")]
    [InlineData("<!-- ", ">")]
    [InlineData("<a ", "")]
    [InlineData("<a x=\"", ">")]
    [InlineData("<a x='>", "")]
    [InlineData("<a<a<a ", ">")]
    [InlineData("</a ", ">")]
    [InlineData("<script ", ">")]
    [InlineData("<a", " x=\">\"")] // a '>' only inside the last quote: the quote-aware scan fails for every tag
    public void HtmlToText_is_linear_on_5_MiB_of_unclosed_markup(string unit, string tail)
    {
        var input = string.Concat(Enumerable.Repeat(unit, 5 * 1024 * 1024 / unit.Length)) + tail;
        if (tail.Length > 0)
        {
            input = ">" + input; // a '>' before and after
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        HtmlText.HtmlToText(input, 100);

        // Wall clock on a shared machine: under load a run has taken 0.7 s. A quadratic scan takes minutes.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"{unit}: {watch.Elapsed}");
    }
}
