using System.Net;
using Tokama.Features.Auth;
using Tokama.Shared.Web.Components.Nav;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.NavLinkProbe;

namespace Tokama.Tests.Shared.Web;

/// <summary><c>/</c> has no page: it sends the reader on.</summary>
public sealed class HomeRedirectTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false, false, "/signin")]
    [InlineData(false, true, "/signin")]
    [InlineData(true, true, "/probe")]
    [InlineData(true, false, "/settings/account")]
    public async Task The_root_redirects_to_sign_in_or_to_the_readers_first_page(bool signedIn, bool mainLink, string target)
    {
        await using var app = await TestHosts.StartWebAsync(
            db.ConnectionString, null,
            mainLink ? [new AuthFeature(), new NavLinkProbeFeature(NavArea.Main, "rss")] : [new AuthFeature()]);
        using var client = TestHosts.Client(app, signedIn);

        using var response = await client.GetAsync("/", Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(target, response.Headers.Location?.OriginalString);
        Assert.True(response.Headers.CacheControl?.NoStore);
        if (target != "/probe") // the probe link has no page of its own
        {
            using var followed = await client.GetAsync(target, Ct);
            Assert.Equal(HttpStatusCode.OK, followed.StatusCode);
        }
    }
}
