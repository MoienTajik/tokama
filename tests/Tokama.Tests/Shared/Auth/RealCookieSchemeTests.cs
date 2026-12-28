using System.Net;
using Tokama.Features.Auth;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Probe;
using static Tokama.Tests.Infrastructure.SignInTestClient;

namespace Tokama.Tests.Shared.Auth;

/// <summary>The real cookie scheme, with no test scheme in front of it: what an anonymous caller and a plain user get.</summary>
public sealed class RealCookieSchemeTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Anonymous_callers_get_401_from_an_api_endpoint_and_a_redirect_from_a_page()
    {
        await using var app = await TestHosts.StartWebAsync(
            db.ConnectionString, null, TestSignIn.Cookie, TestNames.Now, new AuthFeature(), new ProbeFeature());
        using var client = TestHosts.Browser(app);

        using var api = await client.GetAsync("/api/probe/me", Ct);
        using var page = await client.GetAsync("/probe/whoami", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, api.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.StartsWith("/signin?returnUrl=", new Uri(new Uri("https://localhost"), Location(page)).PathAndQuery, StringComparison.Ordinal);
    }
}
