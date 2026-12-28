using Tokama.Tests.Infrastructure;
using static Tokama.Tests.Features.Auth.AuthTestKit;
using static Tokama.Tests.Infrastructure.SignInTestClient;

namespace Tokama.Tests.Features.Auth;

/// <summary>The settings menu with the entry of Auth (Account) and a probe link before it.</summary>
public sealed class SettingsMenuTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string _menu = "<nav class=\"subnav\" aria-label=\"Settings\">";

    /// <summary>The opening tags of the menu links, in order.</summary>
    private static string[] Anchors(string html) =>
        [.. System.Text.RegularExpressions.Regex.Matches(Menu(html), "<a [^>]*>", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)).Select(m => m.Value)];

    private static string Href(string anchor) =>
        System.Text.RegularExpressions.Regex.Match(anchor, "href=\"([^\"]+)\"", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)).Groups[1].Value;

    private static string[] Links(string html) => [.. Anchors(html).Select(Href)];

    /// <summary>The href of the one menu link that is the current page.</summary>
    private static string Current(string html) =>
        Href(Assert.Single(Anchors(html), a => a.Contains("aria-current=\"page\"", StringComparison.Ordinal)));

    private static string Menu(string html) => html[html.IndexOf(_menu, StringComparison.Ordinal)..html.IndexOf("</nav>", html.IndexOf(_menu, StringComparison.Ordinal), StringComparison.Ordinal)];

    private static string Flat(string html) => html.ReplaceLineEndings(" ");

    [Fact]
    public async Task Signed_in_the_menu_lists_the_links_in_order_and_marks_the_current_page()
    {
        await using var app = await StartAsync(db);
        using var browser = TestHosts.Browser(app);
        await SignInAsAsync(browser);

        var page = Flat(await browser.GetStringAsync("/settings/account", Ct));

        Assert.Contains(_menu, page, StringComparison.Ordinal);
        Assert.Equal(["/probe", "/settings/account"], Links(page));
        Assert.Equal("/settings/account", Current(page));
    }

    [Fact]
    public async Task With_Auth_disabled_the_menu_has_no_Account_entry()
    {
        var settings = new Dictionary<string, string?> { ["Auth:Enabled"] = "false" };
        await using var factory = new TokamaWebFactory(db.ConnectionString, settings);
        using var client = factory.CreateSignedInClient();

        var html = await client.GetStringAsync("/settings/notifications", Ct);

        Assert.Contains(_menu, html, StringComparison.Ordinal);
        Assert.DoesNotContain("/settings/account", html, StringComparison.Ordinal);
    }
}
