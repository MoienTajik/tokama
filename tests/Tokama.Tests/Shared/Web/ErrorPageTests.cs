using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Tokama.Shared.Hosting;
using Tokama.Shared.Web.Components.Nav;
using Tokama.Tests.ErrorProbe;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.NavLinkProbe;

namespace Tokama.Tests.Shared.Web;

public sealed partial class ErrorPageTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _oops = "The problem is on Tokama’s side, not yours. Try again in a minute.";

    [Fact]
    public async Task Unknown_path_signed_out_is_a_404_with_the_mascot_and_one_way_home()
    {
        await using var app = await StartAsync(withMainLink: true);

        var (response, html) = await GetAsync(app, "/no-such-page", user: null);
        var main = MainElementOf(html);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("<title>Page not found · Tokama</title>", WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        Assert.Contains("<h1 class=\"display\">", main, StringComparison.Ordinal);
        Assert.Contains("Page not found", Text(main), StringComparison.Ordinal);
        Assert.Contains("There’s nothing at this address.", Text(main), StringComparison.Ordinal);
        Assert.Contains("class=\"mascot\"", main, StringComparison.Ordinal);
        Assert.Equal([("primary", "/", "Back to Tokama")], Buttons(main));
        Assert.DoesNotContain("404", main, StringComparison.Ordinal);
        Assert.DoesNotContain("no-such-page", main, StringComparison.Ordinal);
        AssertNoInlineCode(response, html);
    }

    [Theory]
    [InlineData(true, "/probe", "Go to Probe")]
    [InlineData(false, "/", "Back to Tokama")]
    public async Task Signed_in_home_button_goes_where_the_logo_goes(bool withMainLink, string href, string label)
    {
        await using var app = await StartAsync(withMainLink);

        var (_, html) = await GetAsync(app, "/no-such-page", user: "1");

        Assert.Equal([("primary", href, label)], Buttons(MainElementOf(html)));
        Assert.Contains($"class=\"logo\" href=\"{href}\"", html, StringComparison.Ordinal);
        Assert.Equal(withMainLink, html.Contains("class=\"nav\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Exception_is_a_500_that_leaks_nothing_and_offers_try_again()
    {
        await using var app = await StartAsync(withMainLink: true);

        var (response, html) = await GetAsync(app, "/probe/fail?a=1&b=2", user: "1");
        var main = MainElementOf(html);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("Something went wrong", Text(main), StringComparison.Ordinal);
        Assert.Contains(_oops, Text(main), StringComparison.Ordinal);
        Assert.Contains("class=\"mascot\"", main, StringComparison.Ordinal);
        Assert.Equal([("primary", "/probe/fail?a=1&amp;b=2", "Try again"), ("quiet", "/probe", "Go to Probe")], Buttons(main));
        Assert.DoesNotContain("secret-detail", html, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", html, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", html, StringComparison.Ordinal);
        Assert.DoesNotContain("500", Text(main), StringComparison.Ordinal);
        Assert.DoesNotContain("<form", main, StringComparison.Ordinal);
        AssertNoInlineCode(response, html);
    }

    [Theory]
    [InlineData("/probe/status/400", "1", 400, "That didn’t go through",
        "The page you sent it from may have been open too long. Go back, reload and try again.", false, "/probe", "Go to Probe")]
    [InlineData("/probe/status/429", "1", 429, "Too many tries", "Wait a few minutes, then try again.", false, "/probe", "Go to Probe")]
    [InlineData("/probe/status-open/429", null, 429, "Too many tries", "Wait a few minutes, then try again.", false, "/signin", "Back to sign-in")]
    [InlineData("/probe/status/503?a=1&b=2", "1", 503, "Something went wrong", _oops, true, "/probe/status/503?a=1&amp;b=2", "Try again")]
    public async Task Status_codes_keep_their_code_and_get_their_own_texts(
        string path, string? user, int code, string title, string lead, bool mascot, string primaryHref, string primaryLabel)
    {
        await using var app = await StartAsync(withMainLink: true);

        var (response, html) = await GetAsync(app, path, user);
        var main = MainElementOf(html);

        Assert.Equal(code, (int)response.StatusCode);
        Assert.Contains($"<h1 class=\"display\">{title}</h1>", WebUtility.HtmlDecode(main), StringComparison.Ordinal);
        Assert.Contains(lead, Text(main), StringComparison.Ordinal);
        Assert.Equal(mascot, main.Contains("class=\"mascot\"", StringComparison.Ordinal));
        Assert.Equal(("primary", primaryHref, primaryLabel), Buttons(main)[0]);
    }

    [Theory]
    [InlineData("/error/500", 500, "Something went wrong")]
    [InlineData("/error", 404, "Page not found")]
    [InlineData("/error/200", 404, "Page not found")]
    [InlineData("/error/600", 404, "Page not found")]
    public async Task Direct_visit_answers_the_code_it_shows(string path, int code, string title)
    {
        await using var app = await StartAsync(withMainLink: false);

        var (response, html) = await GetAsync(app, path, user: null);

        Assert.Equal(code, (int)response.StatusCode);
        Assert.Contains(title, Text(MainElementOf(html)), StringComparison.Ordinal);
    }

    private Task<WebApplication> StartAsync(bool withMainLink)
    {
        IFeature[] features = withMainLink
            ? [new ErrorProbeFeature(), new NavLinkProbeFeature(NavArea.Main, "rss")]
            : [new ErrorProbeFeature()];
        return TestHosts.StartWebAsync(db.ConnectionString, null, features);
    }

    private static async Task<(HttpResponseMessage Response, string Html)> GetAsync(WebApplication app, string path, string? user)
    {
        var client = TestHosts.Client(app, signedIn: user is not null);
        var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        return (response, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private static string MainElementOf(string html) => Assert.Single(MainElement().Matches(html)).Value;

    private static string Text(string html) => Spaces().Replace(WebUtility.HtmlDecode(Tags().Replace(html, " ")), " ").Trim();

    /// <summary>Every button-styled link: variant, href as written in the HTML, decoded text.</summary>
    private static List<(string Variant, string Href, string Label)> Buttons(string html) =>
        [.. Button().Matches(html).Select(m => (m.Groups[1].Value, m.Groups[2].Value, Text(m.Groups[3].Value)))];

    private static void AssertNoInlineCode(HttpResponseMessage response, string html)
    {
        var csp = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        Assert.StartsWith("default-src 'none'", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<style", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" style=", html, StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex("<main class=\"shell__main\">.*?</main>", RegexOptions.Singleline)]
    private static partial Regex MainElement();

    [GeneratedRegex("<a class=\"button button--(\\w+)\" href=\"([^\"]*)\">(.*?)</a>", RegexOptions.Singleline)]
    private static partial Regex Button();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex("\\s+")]
    private static partial Regex Spaces();
}
