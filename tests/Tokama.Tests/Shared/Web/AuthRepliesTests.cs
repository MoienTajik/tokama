using System.Data.Common;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tokama.Features.Appearance;
using Tokama.Features.Auth;
using Tokama.Shared.Data;
using Tokama.Shared.Hosting;
using Tokama.Shared.Web.Components.Nav;
using Tokama.Tests.ErrorProbe;
using Tokama.Tests.Features.Auth;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.NavLinkProbe;
using Tokama.Tests.Probe;
using Tokama.Tests.Shared.Ai;
using static Tokama.Tests.Infrastructure.SignInTestClient;

namespace Tokama.Tests.Shared.Web;

/// <summary>What a refused or failed request is answered with, with the real cookie scheme.</summary>
public sealed class AuthRepliesTests(TestDb db) : IClassFixture<TestDb>
{
    private readonly Outage _outage = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_api_refusal_has_its_status_and_no_body()
    {
        await using var app = await StartAsync();
        using var visitor = TestHosts.Browser(app);
        using var user = await SignedInAsync(app);

        await AssertEmptyAsync(visitor, "/api/probe/me", HttpStatusCode.Unauthorized);
        await AssertEmptyAsync(user, "/api/no-such-thing", HttpStatusCode.NotFound);
        using var noToken = await user.PostAsync("/api/probe/post", new FormUrlEncodedContent([]), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
        Assert.Equal("", await noToken.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task An_exception_is_an_empty_500_under_api_and_the_error_page_elsewhere()
    {
        await using var app = await StartAsync();
        using var user = await SignedInAsync(app);

        await AssertEmptyAsync(user, "/api/probe/fail", HttpStatusCode.InternalServerError);
        await AssertEmptyAsync(user, "/api/probe/too-large", HttpStatusCode.RequestEntityTooLarge); // its own status
        using var page = await user.GetAsync("/probe/fail", Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, page.StatusCode);
        Assert.Contains("Something went wrong", await TextAsync(page), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failed_api_request_sends_nothing_the_endpoint_had_set_and_logs_the_error()
    {
        await using var app = await StartAsync();
        var logs = new CapturingLoggerProvider();
        app.Services.GetRequiredService<ILoggerFactory>().AddProvider(logs);
        using var user = await SignedInAsync(app);

        using var response = await user.GetAsync("/api/probe/header-then-fail", Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.False(response.Headers.Contains("X-Probe"));
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Contains(
            logs.Categories.Zip(logs.Levels, logs.Lines),
            x => x.First == "Tokama.Shared.Web.ApiRepliesMiddleware" && x.Second == LogLevel.Error
                && x.Third.Contains("secret-detail", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_error_page_has_no_text_of_its_own_for_401()
    {
        await using var app = await StartAsync();
        using var visitor = TestHosts.Browser(app);

        using var response = await visitor.GetAsync("/error/401", Ct);

        Assert.DoesNotContain("Sign in to see this page.", await TextAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_session_check_that_fails_is_a_500_as_a_signed_out_page_and_the_session_survives()
    {
        await using var app = await StartAsync();
        using var user = await SignedInAsync(app);

        _outage.On = true;
        using var page = await user.GetAsync("/probe/whoami", Ct);
        await AssertEmptyAsync(user, "/api/probe/me", HttpStatusCode.InternalServerError);
        var html = await TextAsync(page);
        _outage.On = false;
        using var after = await user.GetAsync("/probe/whoami", Ct);
        using var signedInPage = await user.GetAsync("/no-such-page", Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, page.StatusCode);
        Assert.Contains("Something went wrong", html, StringComparison.Ordinal);
        Assert.Contains("Back to Tokama", html, StringComparison.Ordinal);
        // The header is the signed-out one, with no slots on a 5xx: no theme menu, and nothing that reads the database.
        Assert.DoesNotContain("class=\"nav\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("appearance-menu", html, StringComparison.Ordinal);
        Assert.Null(page.Headers.Location);
        Assert.False(DeletesCookie(page, "__Host-tokama"));
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        Assert.Contains("class=\"nav\"", await TextAsync(signedInPage), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cancellation_that_is_not_the_readers_is_a_failed_check_like_any_other()
    {
        await using var app = await StartAsync();
        using var user = await SignedInAsync(app);

        _outage.Failure = new TaskCanceledException("not the reader");
        _outage.On = true;
        using var page = await user.GetAsync("/probe/whoami", Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, page.StatusCode);
        Assert.Contains("Something went wrong", await TextAsync(page), StringComparison.Ordinal);
        await AssertEmptyAsync(user, "/api/probe/me", HttpStatusCode.InternalServerError);
    }

    [Fact]
    public async Task A_signed_out_reader_has_no_session_check_to_fail()
    {
        await using var app = await StartAsync();
        using var warm = await SignedInAsync(app); // loads the key ring, as a running host has
        using var visitor = TestHosts.Browser(app);

        _outage.On = true;
        using var response = await visitor.GetAsync("/no-such-page", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task The_stylesheet_runs_no_session_check()
    {
        await using var app = await StartAsync();
        using var user = await SignedInAsync(app);
        using var page = await user.GetAsync("/no-such-page", Ct);
        var href = Regex.Match(await TextAsync(page), "rel=\"stylesheet\" href=\"([^\"]+)\"").Groups[1].Value;

        var queries = _outage.Queries;
        using var up = await user.GetAsync(href, Ct);
        Assert.Equal(queries, _outage.Queries);
        _outage.On = true;
        using var down = await user.GetAsync(href, Ct);

        Assert.All((HttpResponseMessage[])[up, down], response =>
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/css", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("public, max-age=31536000, immutable", response.Headers.GetValues("Cache-Control").Single());
            Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.True(response.Headers.Contains("Content-Security-Policy"));
        });
    }

    private Task<WebApplication> StartAsync() =>
        TestHosts.StartWebAsync(
            db.ConnectionString, null, TestSignIn.Cookie,
            AuthTestKit.Now, new AuthFeature(), new AppearanceFeature(), new ProbeFeature(), new ErrorProbeFeature(),
            new NavLinkProbeFeature(NavArea.Main, "clock"), new OutageFeature(_outage));

    private static async Task<HttpClient> SignedInAsync(WebApplication app)
    {
        var client = TestHosts.Browser(app);
        await SignInAsAsync(client);
        return client;
    }

    private static async Task AssertEmptyAsync(HttpClient client, string path, HttpStatusCode status)
    {
        using var response = await client.GetAsync(path, Ct);

        Assert.Equal(status, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentType);
        Assert.Equal("", await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    private static async Task<string> TextAsync(HttpResponseMessage response) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(Ct));

    /// <summary>While <see cref="On"/>, every query of the host fails.</summary>
    private sealed class Outage : DbCommandInterceptor
    {
        public bool On { get; set; }

        public int Queries;

        public Exception Failure = new TimeoutException("outage");

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Queries);
            return On ? throw Failure : ValueTask.FromResult(result);
        }
    }

    private sealed class OutageFeature(Outage outage) : IFeature
    {
        public void AddServices(FeatureContext context) =>
            context.Services.ConfigureDbContext<TokamaDbContext>(options => options.AddInterceptors(outage));

        public void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
        }
    }
}
