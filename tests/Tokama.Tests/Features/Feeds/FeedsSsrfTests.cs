using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Shared.SafeHttp;
using static Tokama.Tests.Features.Feeds.FeedsHarness;

namespace Tokama.Tests.Features.Feeds;

/// <summary>An address a user types goes through SafeHttp, so none of these reaches a private address.</summary>
public sealed class FeedsSsrfTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _refused = "Tokama can’t read that address.";

    private async Task<int> AllFeedsAsync()
    {
        await using var context = db.NewContext();
        return await context.Feeds.CountAsync(TestContext.Current.CancellationToken);
    }

    private async Task AssertRefusedAsync(HttpClient client, string address)
    {
        var before = await AllFeedsAsync();

        var response = await PostFormAsync(client, "/feeds", ("url", address));

        Assert.Contains(_refused, Text(await BodyAsync(response)), StringComparison.Ordinal);
        Assert.Equal(before, await AllFeedsAsync());
    }

    [Fact]
    public async Task A_loopback_address_is_refused_before_any_request()
    {
        await using var server = await LocalHttpServer.StartAsync(app => app.MapFallback(c => FeedsPageTests.Write(c, "text/html", "x")));
        await using var factory = Factory(db, allowLoopback: false);
        using var client = factory.CreateSignedInClient();

        await AssertRefusedAsync(client, server.BaseUrl.AbsoluteUri);

        Assert.Equal(0, server.Requests);
    }

    [Theory]
    [InlineData("http://10.0.0.1/")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://[fd00::1]/")]
    [InlineData("http://[::ffff:10.0.0.1]/")]
    [InlineData("http://localhost/")]
    [InlineData("http://postgres/")]
    [InlineData("https://example.com:8443/")]
    [InlineData("http://user:pw@example.com/")]
    public async Task A_private_or_blocked_address_is_refused_without_a_lookup(string address)
    {
        var dns = new FakeDnsResolver(FakeDnsResolver.Ips("93.184.216.34"));
        await using var factory = Factory(db, allowLoopback: false, dns: dns);
        using var client = factory.CreateSignedInClient();

        await AssertRefusedAsync(client, address);

        Assert.Equal(0, dns.Calls);
    }

    [Fact]
    public async Task A_redirect_to_a_private_address_is_refused_whether_typed_or_linked()
    {
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/go", c =>
            {
                c.Response.Redirect("http://169.254.169.254/latest/meta-data/");
                return Task.CompletedTask;
            });
            app.MapGet("/", c => FeedsPageTests.Write(c, "text/html", "<html><head><link rel=\"alternate\" type=\"application/rss+xml\" href=\"/go\"></head></html>"));
        });
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();

        await AssertRefusedAsync(client, server.Url("/go").AbsoluteUri);
        await AssertRefusedAsync(client, server.BaseUrl.AbsoluteUri);
    }

    [Fact]
    public async Task A_name_that_resolves_to_a_private_address_is_refused()
    {
        var dns = new FakeDnsResolver(FakeDnsResolver.Ips("10.0.0.7"));
        await using var factory = Factory(db, dns: dns);
        using var client = factory.CreateSignedInClient();

        await AssertRefusedAsync(client, "http://intranet-feed.example/");

        Assert.True(dns.Calls >= 1);
    }

    // Uri.TryCreate accepts these hosts, and they cannot be written back.
    [Theory]
    [InlineData("https://\u00AD.example/feed")]
    [InlineData("//\u00AD.example/feed")]
    public async Task A_typed_address_with_an_unreadable_host_is_refused(string address)
    {
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();

        await AssertRefusedAsync(client, address);
    }

    [Theory]
    [InlineData("http://\u00AD.example/feed")]
    [InlineData("\\\\\u202E\\x")] // Uri.TryCreate throws
    [InlineData("file://\u202A")] // Uri.TryCreate throws
    public async Task A_redirect_to_an_unreadable_host_is_refused(string location)
    {
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/go", c =>
        {
            // The client reads Location as UTF-8, and the server writes each character as one byte.
            c.Response.Redirect(Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(location)));
            return Task.CompletedTask;
        }));
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();

        await AssertRefusedAsync(client, server.Url("/go").AbsoluteUri);
    }

    [Fact]
    public async Task A_page_with_bad_feed_links_is_added_through_its_good_one()
    {
        const string link = "<link rel=\"alternate\" type=\"application/rss+xml\" href=";
        var page = $"<html><head><base href=\"\\\\&#x202E;\\x\">{link}\"https://&#xAD;.example/feed\">{link}\"\\\\&#x202E;\\x\">{link}\"/good.xml\"></head></html>";
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/", c => FeedsPageTests.Write(c, "text/html; charset=utf-8", page));
            app.MapGet("/good.xml", c => FeedsPageTests.Write(c, "application/rss+xml; charset=utf-8", Fixture("rss2.xml")
                .Replace("<channel>", "<channel><link>\\\\\u202E\\x</link>", StringComparison.Ordinal)));
        });
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();

        using var response = await PostFormAsync(client, "/feeds", ("url", server.BaseUrl.AbsoluteUri));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Single(await SubscribedFeedIdsAsync(db));
        Assert.NotNull(await FindFeedAsync(db, server.Url("/good.xml").AbsoluteUri));
    }
}
