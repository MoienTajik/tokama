using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Saves;

/// <summary>What <c>extension/extract.js</c> takes from a page, in a real browser.</summary>
public sealed class ExtensionExtractTests(BrowserFixture browser) : IClassFixture<BrowserFixture>
{
    private static readonly string _sentences = string.Join(' ', Enumerable.Repeat(
        "The heat pump ran all winter, and the bill was lower than the gas bill of the year before.", 12));

    private sealed record Extracted(string Url, string Title, string Text);

    private async Task<Extracted?> ExtractAsync(string body, string contentType = "text/html")
    {
        var served = contentType == "text/html" ? $"<!doctype html><meta charset=utf-8><title>A title</title><body>{body}</body>" : body;
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/page", () => Results.Content(served, contentType + "; charset=utf-8")));
        await using var context = await browser.NewContextAsync();
        var page = await context.NewPageAsync();
        await page.GotoAsync(server.Url("page").ToString());

        // Indirect eval: it works in a document without a head too. Twice, as two clicks on Save in one tab do.
        for (var i = 0; i < 2; i++)
        {
            foreach (var script in new[] { "vendor/Readability.js", "extract.js" })
            {
                await page.EvaluateAsync("source => { (0, eval)(source); }", File.ReadAllText(ExtensionFiles.Path(script)));
            }
        }

        return JsonSerializer.Deserialize<Extracted?>(await page.EvaluateAsync<string>("() => JSON.stringify(extract())"), JsonSerializerOptions.Web);
    }

    [Fact]
    public async Task An_article_comes_without_the_navigation_and_the_comments()
    {
        var found = await ExtractAsync(
            $"""
            <nav><a href="/">Home of the site</a> <a href="/shop">Visit our shop</a></nav>
            <article><h1>Heat pumps</h1><p>{_sentences}</p><p>{_sentences}</p></article>
            <div class="comments"><p>First comment!</p></div>
            """);

        Assert.Equal("A title", found!.Title);
        Assert.EndsWith("/page", found.Url, StringComparison.Ordinal);
        Assert.Contains("The heat pump ran all winter", found.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Visit our shop", found.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("First comment", found.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Words_of_neighbouring_blocks_stay_apart()
    {
        // No white space between the tags, as on a minified page.
        var found = await ExtractAsync(
            $"<article><h1>Heading</h1><p>{_sentences}</p><p>Then.</p><ul><li>one</li><li>two</li></ul>"
            + "<p>line<br>break</p><table><tr><td>left</td><td>right</td></tr></table></article>");

        var words = found!.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        Assert.All(["Heading", "Then.", "one", "two", "line", "break", "left", "right"], word => Assert.Contains(word, words));
    }

    [Fact]
    public async Task When_Readability_finds_no_article_the_text_of_main_is_taken()
    {
        var found = await ExtractAsync("<footer>Outside the main part</footer><main><footer>Opening hours: 9 to 5</footer></main>");

        Assert.Equal("Opening hours: 9 to 5", found!.Text.Trim());
    }

    [Fact]
    public async Task The_text_is_cut_at_100000_characters_without_half_a_character()
    {
        var found = await ExtractAsync($"<main><footer>{new string('a', 99_999)}\U0001F600{new string('b', 50_000)}</footer></main>");

        Assert.Equal(new string('a', 99_999) + "\uFFFD", found!.Text);
    }

    [Fact]
    public async Task Markup_in_the_text_stays_text()
    {
        var found = await ExtractAsync($"<article><p>{_sentences} Type &lt;/text&gt; and &lt;script&gt;alert(1)&lt;/script&gt; here.</p></article>");

        Assert.Contains("Type </text> and <script>alert(1)</script> here.", found!.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("image/svg+xml", "<svg xmlns='http://www.w3.org/2000/svg'><text>no</text></svg>")]
    [InlineData("application/json", "{}")]
    public async Task A_tab_that_is_not_a_page_gives_nothing(string contentType, string body) =>
        Assert.Null(await ExtractAsync(body, contentType));
}
