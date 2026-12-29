using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Shared.SafeHttp;
using static Tokama.Tests.Features.Feeds.FeedsHarness;

namespace Tokama.Tests.Features.Feeds;

/// <summary>An address a user types goes through SafeHttp, so none of these reaches a private address without being asked about.</summary>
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

        var page = Text(await BodyAsync(await PostFormAsync(client, "/feeds", ("url", server.BaseUrl.AbsoluteUri))));

        Assert.Contains("Tokama never reads from this address. It belongs to the machine Tokama runs on.", page, StringComparison.Ordinal);
        Assert.Equal(0, server.Requests);
    }

    [Theory]
    [InlineData("http://10.0.0.1/", "10.0.0.1:80")]
    [InlineData("http://[fd00::1]/", "[fd00::1]:80")]
    [InlineData("http://[::ffff:10.0.0.1]/", "10.0.0.1:80")]
    public async Task A_private_address_is_asked_about_without_a_lookup(string address, string host)
    {
        var dns = new FakeDnsResolver(FakeDnsResolver.Ips("93.184.216.34"));
        await using var factory = Factory(db, allowLoopback: false, dns: dns);
        using var client = factory.CreateSignedInClient();

        var page = Text(await BodyAsync(await PostFormAsync(client, "/feeds", ("url", address))));

        Assert.Contains($"Allow Tokama to read from {host}?", page, StringComparison.Ordinal);
        Assert.Equal(0, dns.Calls);
    }

    [Theory]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://localhost/")]
    public async Task An_address_that_is_never_read_is_refused_without_a_lookup(string address)
    {
        var dns = new FakeDnsResolver(FakeDnsResolver.Ips("93.184.216.34"));
        await using var factory = Factory(db, allowLoopback: false, dns: dns);
        using var client = factory.CreateSignedInClient();

        var page = Text(await BodyAsync(await PostFormAsync(client, "/feeds", ("url", address))));

        Assert.Contains("Tokama never reads from this address.", page, StringComparison.Ordinal);
        Assert.Equal(0, dns.Calls);
    }

    // With a public answer. A name can also be at home, so it is looked up once.
    [Theory]
    [InlineData("http://postgres/", 1)]
    [InlineData("https://example.com:8443/", 1)]
    [InlineData("http://user:pw@example.com/", 0)]
    public async Task A_blocked_address_is_refused(string address, int lookups)
    {
        var dns = new FakeDnsResolver(FakeDnsResolver.Ips("93.184.216.34"));
        await using var factory = Factory(db, allowLoopback: false, dns: dns);
        using var client = factory.CreateSignedInClient();

        await AssertRefusedAsync(client, address);

        Assert.Equal(lookups, dns.Calls);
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
    public async Task A_name_that_resolves_to_a_private_address_is_asked_about()
    {
        var dns = new FakeDnsResolver(FakeDnsResolver.Ips("10.0.0.7"));
        await using var factory = Factory(db, dns: dns);
        using var client = factory.CreateSignedInClient();

        var page = Text(await BodyAsync(await PostFormAsync(client, "/feeds", ("url", "http://intranet-feed.example/"))));

        Assert.Contains("Allow Tokama to read from intranet-feed.example:80?", page, StringComparison.Ordinal);
        Assert.Equal(1, dns.Calls);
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
