using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Tokama.Tests.Infrastructure;
using static Tokama.Tests.Features.Auth.AuthTestKit;
using static Tokama.Tests.Infrastructure.SignInTestClient;

namespace Tokama.Tests.Features.Auth;

/// <summary>Sign out, sign out everywhere and what ends a session. The session cookie is the app's own.</summary>
public sealed class SessionTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<HttpStatusCode> ProbeAsync(HttpClient client) =>
        (await client.GetAsync("/api/probe/me", Ct)).StatusCode;

    [Fact]
    public async Task Sign_out_everywhere_ends_every_session_of_the_user_and_needs_the_token()
    {
        await using var app = await StartAsync(db);
        using var a = TestHosts.Browser(app);
        using var b = TestHosts.Browser(app);
        await SignInAsAsync(a);
        await SignInAsAsync(b);
        var token = await AntiforgeryTokenAsync(a, "/settings/account");

        using var without = await a.PostAsync("/settings/account/signout-all", new FormUrlEncodedContent([]), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, without.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await ProbeAsync(a));

        using var done = await a.PostAsync(
            "/settings/account/signout-all",
            new FormUrlEncodedContent([new("__RequestVerificationToken", token)]),
            Ct);

        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        Assert.Equal("/signin?notice=signedout-all", Location(done));
        var notice = await a.GetStringAsync(Location(done), Ct);
        Assert.Contains("You’re signed out everywhere.", WebUtility.HtmlDecode(notice), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, await ProbeAsync(a));
        Assert.Equal(HttpStatusCode.Unauthorized, await ProbeAsync(b));
        using var page = await b.GetAsync("/settings/account", Ct);
        Assert.StartsWith("/signin", new Uri(new Uri("https://localhost"), Location(page)).PathAndQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sign_out_ends_this_browser_and_needs_the_token()
    {
        await using var app = await StartAsync(db);
        using var browser = TestHosts.Browser(app);
        await SignInAsAsync(browser);
        var token = await AntiforgeryTokenAsync(browser, "/settings/account");

        using var without = await browser.PostAsync("/signout", new FormUrlEncodedContent([]), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, without.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await ProbeAsync(browser));

        using var done = await browser.PostAsync("/signout", new FormUrlEncodedContent([new("__RequestVerificationToken", token)]), Ct);

        Assert.Equal("/signin?notice=signedout", Location(done));
        Assert.Equal(HttpStatusCode.Unauthorized, await ProbeAsync(browser));
    }

    [Fact]
    public async Task A_session_ends_after_31_idle_days()
    {
        await using var app = await StartAsync(db);
        using var browser = TestHosts.Browser(app);
        await SignInAsAsync(browser);

        ((FakeTimeProvider)app.Services.GetRequiredService<TimeProvider>()).Advance(TimeSpan.FromDays(31));

        Assert.Equal(HttpStatusCode.Unauthorized, await ProbeAsync(browser));
    }

    [Fact]
    public async Task Use_keeps_a_session_alive_with_no_end()
    {
        await using var app = await StartAsync(db);
        using var browser = TestHosts.Browser(app);
        await SignInAsAsync(browser);
        var clock = (FakeTimeProvider)app.Services.GetRequiredService<TimeProvider>();

        foreach (var _ in Enumerable.Range(0, 10))
        {
            clock.Advance(TimeSpan.FromDays(20));
            Assert.Equal(HttpStatusCode.OK, await ProbeAsync(browser));
        }
    }

    [Fact]
    public async Task A_cookie_without_the_user_or_the_accounts_stamp_is_not_accepted()
    {
        var userId = TestOwner.Id;
        await using var app = await StartAsync(db);
        using var client = TestHosts.Client(app);
        var format = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get("tokama").TicketDataFormat;
        var now = DateTimeOffset.UtcNow;

        // A null stamp leaves the claim out.
        string Forge(bool user, string? stamp)
        {
            var claims = new List<Claim>();
            if (user)
            {
                claims.Add(new Claim(ClaimTypes.NameIdentifier, userId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }

            if (stamp is not null)
            {
                claims.Add(new Claim("sv", stamp));
            }

            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "tokama"));
            var properties = new AuthenticationProperties { ExpiresUtc = now.AddDays(1), IsPersistent = true };
            return format.Protect(new AuthenticationTicket(principal, properties, "tokama"));
        }

        async Task<HttpStatusCode> SendAsync(string cookie)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/probe/me");
            request.Headers.Add("Cookie", "__Host-tokama=" + cookie);
            using var response = await client.SendAsync(request, Ct);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, await SendAsync(Forge(user: true, TestAccount.Stamp)));
        Assert.Equal(HttpStatusCode.Unauthorized, await SendAsync(Forge(user: false, TestAccount.Stamp)));
        foreach (var stamp in new[] { null, "", "1", "another stamp" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await SendAsync(Forge(user: true, stamp)));
        }

        // After a reset the account has no stamp, and no cookie has one that matches nothing.
        await using (var context = db.NewContext())
        {
            await TestAccount.RemovePasswordAsync(context);
        }

        foreach (var stamp in new[] { null, "", TestAccount.Stamp })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await SendAsync(Forge(user: true, stamp)));
        }
    }

    [Fact]
    public async Task A_cookie_from_one_host_is_accepted_by_a_host_started_later_on_the_same_database()
    {
        var userId = TestOwner.Id;
        await using var first = await StartAsync(db);
        using var browser = TestHosts.Browser(first);
        using var signedIn = await browser.GetAsync($"{TestCookieSignIn.Path}/{userId}", Ct);
        var cookie = signedIn.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-tokama=", StringComparison.Ordinal)).Split(';')[0];

        // Both hosts of this process could fall back to the same folder of .NET's own; the file proves the keys are in ours.
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(TestDataFolder.For(db.ConnectionString), "keys"), "key-*.xml"));

        await using var second = await StartAsync(db);
        using var client = TestHosts.Client(second);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/probe/me");
        request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
