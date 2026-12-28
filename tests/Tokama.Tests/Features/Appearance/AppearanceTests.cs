using System.Globalization;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Rendering;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Appearance;

public sealed partial class AppearanceTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _oldPage = "/settings/appearance";
    private const string _trigger = "popovertarget=\"appearance-menu\"";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null)]
    [InlineData("neon")]
    public async Task Without_a_known_theme_in_the_cookie_the_page_matches_the_device(string? cookie)
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateClient();
        if (cookie is not null)
        {
            client.DefaultRequestHeaders.Add("Cookie", "__Host-tokama-theme=" + cookie);
        }

        var html = await client.GetStringAsync("/signin", Ct);

        AssertTheme(html, "system", "Match my device", "monitor");
    }

    [Theory]
    [InlineData("light", "Light", "sun", "/signin", false)]
    [InlineData("dark", "Night", "moon", "/settings/notifications", true)]
    [InlineData("system", "Match my device", "monitor", "/settings/notifications?saved=1&x=%C3%A9", true)]
    public async Task A_choice_is_saved_and_the_reader_stays_on_the_page(
        string theme, string label, string icon, string path, bool signedIn)
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = await ClientAsync(factory, signedIn);
        var menu = await client.GetStringAsync(path, Ct);
        var returnUrl = WebUtility.HtmlDecode(ReturnUrlRegex().Match(menu).Groups[1].Value);

        using var response = await PostAsync(client, menu, theme, returnUrl);

        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal(path, response.Headers.Location?.OriginalString);
        var cookie = Assert.Single(ThemeCookies(response));
        Assert.StartsWith($"__Host-tokama-theme={theme};", cookie, StringComparison.Ordinal);
        Assert.All(
            (string[])["httponly", "samesite=lax", "secure", "path=/", "max-age=31536000"],
            part => Assert.Contains(part, cookie, StringComparison.OrdinalIgnoreCase));
        AssertTheme(await client.GetStringAsync(path, Ct), theme, label, icon);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://evil.example/")]
    [InlineData("//evil.example")]
    [InlineData("/\\evil.example")]
    [InlineData("2001 characters")]
    public async Task A_return_address_off_the_site_or_too_long_leads_home(string? returnUrl)
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = await ClientAsync(factory, signedIn: false);
        var menu = await client.GetStringAsync("/signin", Ct);

        using var response = await PostAsync(
            client, menu, "light", returnUrl == "2001 characters" ? "/" + new string('a', 2000) : returnUrl);

        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
        Assert.Single(ThemeCookies(response));
    }

    [Theory]
    [InlineData("neon", true)]
    [InlineData("light", false)]
    public async Task An_unknown_theme_or_a_missing_antiforgery_token_gives_400_and_no_cookie(string theme, bool withToken)
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = await ClientAsync(factory, signedIn: false);
        var menu = await client.GetStringAsync("/signin", Ct);

        using var response = await PostAsync(client, withToken ? menu : "", theme, "/signin");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(ThemeCookies(response));
    }

    [Theory]
    [InlineData("/signin", false, "/signin")]
    [InlineData("/settings/notifications", true, "/settings/notifications")]
    [InlineData("/no-such-page", false, "/")]
    public async Task Every_page_has_one_theme_menu(string path, bool signedIn, string returnUrl)
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = await ClientAsync(factory, signedIn);

        using var response = await client.GetAsync(path, Ct);
        var html = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(2, html.Split(_trigger).Length);
        Assert.Equal(2, html.Split("id=\"appearance-menu\"").Length);
        // A popover: the menu is closed until the reader opens it.
        Assert.Contains("id=\"appearance-menu\" popover>", html, StringComparison.Ordinal);
        Assert.Equal(returnUrl, ReturnUrlRegex().Match(html).Groups[1].Value);
    }

    [Fact]
    public async Task With_the_feature_off_there_is_no_menu_or_endpoint_and_the_cookie_still_counts()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString, new Dictionary<string, string?> { ["Appearance:Enabled"] = "false" });
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", "__Host-tokama-theme=dark");

        var html = await client.GetStringAsync("/signin", Ct);
        using var post = await client.PostAsync("/theme", new FormUrlEncodedContent([new("theme", "light")]), Ct);

        Assert.DoesNotContain("appearance", html, StringComparison.Ordinal);
        Assert.Contains("data-theme=\"dark\"", html, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
    }

    [Fact]
    public async Task The_old_page_and_its_links_are_gone()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var visitor = await ClientAsync(factory, signedIn: false);
        using var user = await ClientAsync(factory, signedIn: true);

        using var signedOut = await visitor.GetAsync(_oldPage, Ct);
        using var signedIn = await user.GetAsync(_oldPage, Ct);
        var signIn = await visitor.GetStringAsync("/signin", Ct);
        var settings = await user.GetStringAsync("/settings/notifications", Ct);

        Assert.Equal(HttpStatusCode.NotFound, signedOut.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, signedIn.StatusCode);
        Assert.DoesNotContain(_oldPage, signIn, StringComparison.Ordinal);
        Assert.DoesNotContain(_oldPage, settings, StringComparison.Ordinal);
    }

    /// <summary>A browser that does not follow redirects, signed in when asked.</summary>
    private static async Task<HttpClient> ClientAsync(TokamaWebFactory factory, bool signedIn)
    {
        var client = factory.CreateSignInClient();
        if (signedIn)
        {
            client.DefaultRequestHeaders.Add(TestAuthHandler.HeaderName, "1");
        }

        return client;
    }

    /// <summary>Posts the menu's form with the token of <paramref name="page"/>, when it has one.</summary>
    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string page, string theme, string? returnUrl)
    {
        var fields = new Dictionary<string, string> { ["theme"] = theme };
        if (returnUrl is not null)
        {
            fields["returnUrl"] = returnUrl;
        }

        if (TokenRegex().Match(page) is { Success: true } token)
        {
            fields["__RequestVerificationToken"] = token.Groups[1].Value;
        }

        return client.PostAsync("/theme", new FormUrlEncodedContent(fields), Ct);
    }

    private static IEnumerable<string> ThemeCookies(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? cookies.Where(c => c.StartsWith("__Host-tokama-theme=", StringComparison.Ordinal))
            : [];

    /// <summary>The page is drawn in the theme, and the button (its label and icon) and the menu say so.</summary>
    private static void AssertTheme(string html, string theme, string label, string icon)
    {
        Assert.Contains($"<html lang=\"en\" data-theme=\"{theme}\">", html, StringComparison.Ordinal);
        Assert.Contains($"aria-label=\"Theme: {label}\"", html, StringComparison.Ordinal);
        Assert.Contains($"title=\"Theme\">{Markup(Tokama.Shared.Web.Components.Icon.Icons.Svg(icon))}</button>", html, StringComparison.Ordinal);
        var pressed = Assert.Single(PressedItemRegex().Matches(html));
        Assert.Equal(theme, pressed.Groups[1].Value);
    }

    private static string Markup(TagBuilder content)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        content.WriteTo(writer, HtmlEncoder.Default);
        return writer.ToString();
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();

    [GeneratedRegex("name=\"returnUrl\" value=\"([^\"]*)\"")]
    private static partial Regex ReturnUrlRegex();

    [GeneratedRegex("<button class=\"appearance__item\"[^>]*value=\"([^\"]+)\" aria-pressed=\"true\"")]
    private static partial Regex PressedItemRegex();
}
