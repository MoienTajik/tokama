using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Tokama.Shared.Auth;
using Tokama.Shared.Hosting;
using Tokama.Shared.Web;
using Tokama.Shared.Web.Styling;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Web;

/// <summary>Cookies over http and https, with the real cookie scheme, antiforgery and TempData.</summary>
public sealed partial class CookieSecurityTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("http", null, false)]
    [InlineData("https", null, true)]
    [InlineData("http", "https", true)]
    [InlineData("http", "HTTPS", true)]
    [InlineData("http", "https, http", true)]
    [InlineData("http", "http, https", false)]
    [InlineData("http", "", false)]
    [InlineData("https", "http", true)] // the connection itself is https
    public async Task Every_cookie_is_Secure_and_prefixed_exactly_on_https(string scheme, string? forwarded, bool https)
    {
        await using var app = await StartAsync();
        var browser = new Jar(app, scheme, forwarded);
        var prefix = https ? "__Host-" : "";

        var token = await browser.TokenAsync();
        browser.AssertWritten($"{prefix}tokama-csrf", https);
        await browser.PostAsync("/cookies/signin?size=10", token);
        browser.AssertWritten($"{prefix}tokama", https);

        // The token was made before the sign-in, so the next posts need one of the signed-in user.
        token = await browser.TokenAsync();
        await browser.PostAsync("/cookies/theme", token);
        browser.AssertWritten($"{prefix}tokama-theme", https);
        Assert.Equal("dark", await browser.GetAsync("/cookies/theme"));
        await browser.PostAsync("/cookies/flag", token);
        browser.AssertWritten($"{prefix}tokama-temp", https);

        // Read back under the same names: the session and the flag. The flag's cookie is deleted by that name.
        Assert.Equal("7 True", await browser.GetAsync("/cookies/who"));
        browser.AssertWritten($"{prefix}tokama-temp", https);
        Assert.Equal("7 False", await browser.GetAsync("/cookies/who"));

        await browser.PostAsync("/cookies/signout", token);
        browser.AssertWritten($"{prefix}tokama", https);
        Assert.False(browser.Cookies.ContainsKey($"{prefix}tokama"));
    }

    [Theory]
    [InlineData("http", "")]
    [InlineData("https", "__Host-")]
    public async Task A_long_session_in_chunks_is_read_and_removed(string scheme, string prefix)
    {
        await using var app = await StartAsync();
        var browser = new Jar(app, scheme, null);

        await browser.PostAsync("/cookies/signin?size=9000", await browser.TokenAsync());

        browser.AssertWritten($"{prefix}tokamaC1", scheme == "https");
        Assert.Equal("7 False", await browser.GetAsync("/cookies/who"));

        await browser.PostAsync("/cookies/signout", await browser.TokenAsync());

        Assert.Equal([$"{prefix}tokama-csrf"], browser.Cookies.Keys); // the session and all its chunks are gone
    }

    [Theory]
    [InlineData("https", "__Host-tokama", "tokama")]
    [InlineData("http", "tokama", "__Host-tokama")]
    [InlineData("https", "__Host-tokama", "TOKAMA")] // ASP.NET Core finds a cookie without regard to case
    [InlineData("https", "__Host-tokama", "Tokama")]
    [InlineData("https", "__Host-tokama", "__HOST-tokama")] // a browser may not protect this spelling
    [InlineData("https", "__Host-tokama", "__Host-TOKAMA")]
    [InlineData("http", "tokama", "TOKAMA")]
    public async Task Only_the_names_of_the_requests_own_scheme_are_read(string scheme, string own, string other)
    {
        await using var app = await StartAsync();
        var browser = new Jar(app, scheme, null);
        await browser.PostAsync("/cookies/signin?size=10", await browser.TokenAsync());
        var value = browser.Cookies[own];

        browser.Cookies.Clear();
        browser.Cookies[other] = value;

        using var response = await browser.SendAsync(HttpMethod.Get, "/cookies/who");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    [Fact]
    public async Task Another_spelling_beside_the_session_cookie_changes_nothing()
    {
        await using var app = await StartAsync();
        var browser = new Jar(app, "https", null);
        await browser.PostAsync("/cookies/signin?size=10", await browser.TokenAsync());
        browser.Cookies["TOKAMA"] = "planted"; // after the real one, so it would win a lookup without regard to case

        Assert.Equal("7 False", await browser.GetAsync("/cookies/who"));
    }

    [Fact]
    public async Task An_antiforgery_cookie_in_another_spelling_is_not_read()
    {
        await using var app = await StartAsync();
        var browser = new Jar(app, "https", null);
        var token = await browser.TokenAsync();
        Assert.True(browser.Cookies.Remove("__Host-tokama-csrf", out var cookie));
        browser.Cookies["TOKAMA-CSRF"] = cookie!;

        using var response = await browser.SendAsync(HttpMethod.Post, "/cookies/signin?size=10", token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("http", "https")]
    [InlineData("https", "http")]
    public async Task A_forged_header_changes_no_redirect(string scheme, string forwarded)
    {
        await using var app = await StartAsync();

        using var response = await new Jar(app, scheme, forwarded).SendAsync(HttpMethod.Get, "/cookies/who");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/signin?", response.Headers.Location!.OriginalString, StringComparison.Ordinal); // relative: no scheme to get wrong
    }

    [Theory]
    [InlineData("http", "nas", null, true)]
    [InlineData("http", "192.0.2.4", null, true)]
    [InlineData("http", "nas", "https", false)]
    [InlineData("https", "nas", null, false)]
    [InlineData("http", "localhost", null, false)]
    [InlineData("http", "LocalHost", null, false)]
    [InlineData("http", "127.0.0.1", null, false)]
    [InlineData("http", "[::1]", null, false)]
    public void Plain_http_to_another_machine_crosses_the_network_in_clear(string scheme, string host, string? forwarded, bool clear)
    {
        var request = new DefaultHttpContext().Request;
        request.Scheme = scheme;
        request.Host = new HostString(host, 8080);
        if (forwarded is not null)
        {
            request.Headers["X-Forwarded-Proto"] = forwarded;
        }

        Assert.Equal(clear, RequestScheme.CrossesNetworkInClear(request));
    }

    [Theory]
    [InlineData("true")]
    [InlineData("True")]
    public async Task The_frameworks_forwarded_headers_switch_stops_the_start(string value)
    {
        var settings = new Dictionary<string, string?> { ["ForwardedHeaders_Enabled"] = value };

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => TestHosts.StartWebAsync(db.ConnectionString, settings, new CookieFeature()));

        Assert.Contains("ASPNETCORE_FORWARDEDHEADERS_ENABLED", refused.Message, StringComparison.Ordinal);
    }

    private Task<WebApplication> StartAsync() =>
        TestHosts.StartWebAsync(db.ConnectionString, null, TestSignIn.Cookie, null, new CookieFeature());

    private sealed class CookieFeature : IFeature
    {
        public void AddServices(FeatureContext context)
        {
        }

        public void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapGet("/cookies/form", (HttpContext context, IAntiforgery antiforgery) =>
                antiforgery.GetAndStoreTokens(context).RequestToken!).AllowAnonymous();
            endpoints.MapPost("/cookies/signin", (int size, HttpContext context) => context.SignInAsync(
                AuthSchemes.Cookie,
                new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, "7"), new Claim("pad", new string('x', size))], AuthSchemes.Cookie))))
                .AllowAnonymous().RequireAntiforgery();
            endpoints.MapPost("/cookies/signout", (HttpContext context, HttpResponse _) => context.SignOutAsync(AuthSchemes.Cookie))
                .AllowAnonymous().RequireAntiforgery();
            endpoints.MapPost("/cookies/theme", (HttpResponse response) => ThemeCookie.Write(response, "dark"))
                .AllowAnonymous().RequireAntiforgery();
            endpoints.MapGet("/cookies/theme", (HttpRequest request) => request.Cookies[ThemeCookie.Name] ?? "").AllowAnonymous();
            endpoints.MapPost("/cookies/flag", (HttpContext context, ITempDataDictionaryFactory factory) =>
            {
                var tempData = factory.GetTempData(context);
                tempData["Saved"] = true;
                tempData.Save();
            }).AllowAnonymous().RequireAntiforgery();
            endpoints.MapGet("/cookies/who", (HttpContext context, ITempDataDictionaryFactory factory) =>
            {
                var tempData = factory.GetTempData(context);
                var saved = tempData["Saved"] is true;
                tempData.Save();
                return $"{context.User.FindFirstValue(ClaimTypes.NameIdentifier)} {saved}";
            });
        }
    }

    /// <summary>A browser's cookies, kept by hand: the client's own jar would hide what was written.</summary>
    private sealed partial class Jar(WebApplication app, string scheme, string? forwarded)
    {
        private List<string> _last = [];

        public Dictionary<string, string> Cookies { get; } = new(StringComparer.Ordinal);

        public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? token = null)
        {
            using var client = new HttpClient(app.GetTestServer().CreateHandler()) { BaseAddress = new Uri($"{scheme}://localhost") };
            using var request = new HttpRequestMessage(method, path);
            if (forwarded is not null)
            {
                request.Headers.TryAddWithoutValidation("X-Forwarded-Proto", forwarded);
            }

            if (token is not null)
            {
                request.Headers.Add("RequestVerificationToken", token);
            }

            if (Cookies.Count > 0)
            {
                request.Headers.Add("Cookie", string.Join("; ", Cookies.Select(c => $"{c.Key}={c.Value}")));
            }

            var response = await client.SendAsync(request, Ct);
            _last = response.Headers.TryGetValues("Set-Cookie", out var written) ? [.. written] : [];
            foreach (var cookie in _last)
            {
                var pair = cookie.Split(';')[0].Split('=', 2);
                if (Expired().IsMatch(cookie))
                {
                    Cookies.Remove(pair[0]);
                }
                else
                {
                    Cookies[pair[0]] = pair[1];
                }
            }

            return response;
        }

        public async Task<string> GetAsync(string path)
        {
            using var response = await SendAsync(HttpMethod.Get, path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadAsStringAsync(Ct);
        }

        public async Task<string> TokenAsync() => (await GetAsync("/cookies/form")).Trim('"');

        public async Task PostAsync(string path, string token)
        {
            using var response = await SendAsync(HttpMethod.Post, path, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        /// <summary>The last answer wrote (or deleted) this cookie, with the flag as given.</summary>
        public void AssertWritten(string name, bool secure)
        {
            var cookie = Assert.Single(_last, c => c.StartsWith(name + "=", StringComparison.Ordinal));
            Assert.Equal(secure, cookie.Contains("; secure", StringComparison.OrdinalIgnoreCase));
            Assert.Contains("; path=/", cookie, StringComparison.OrdinalIgnoreCase);
        }

        [GeneratedRegex("expires=Thu, 01 Jan 1970", RegexOptions.IgnoreCase)]
        private static partial Regex Expired();
    }
}
