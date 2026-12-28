using System.Net;
using System.Text;
using Tokama.Tests.Features.DigestPage;
using Tokama.Tests.Infrastructure;
using static Tokama.Tests.Features.Feeds.FeedsHarness;

namespace Tokama.Tests.Shared.Web;

/// <summary>No page writes what a reader typed, imported or reads into the log.</summary>
public sealed class PageLogTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_pages_log_no_content()
    {
        var reader = await DigestPageSeed.CreateAsync(db);
        var digest = await reader.DigestAsync(headline: "The canary headline", considered: 1);
        await reader.PickAsync(digest, 1, "A canary pick", p => p.Summary = "A canary summary.");
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        factory.ClientOptions.AllowAutoRedirect = false;
        using var client = factory.CreateSignedInClient();

        var saved = await PostFormAsync(client, "/interests", "/interests", ("text", "### Canary\n- [high] Canary: canary"));
        var imported = await PostOpmlAsync(client, Encoding.UTF8.GetBytes(
            "<?xml version=\"1.0\"?><opml version=\"2.0\"><head><title>canary</title></head><body>" +
            "<outline type=\"rss\" text=\"The canary feed\" title=\"The canary feed\" xmlUrl=\"https://canary.example/canary/feed.xml\"/>" +
            "</body></opml>"));
        var feeds = await client.GetStringAsync("/feeds", Ct);
        var today = await client.GetStringAsync("/today", Ct);

        // A save with problems answers 200 too: the redirect and its message prove that this one worked.
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        Assert.Contains("Saved.", await client.GetStringAsync(saved.Headers.Location, Ct), StringComparison.Ordinal);
        Assert.Contains("Added 1 feed.", await BodyAsync(imported), StringComparison.Ordinal);
        Assert.Contains("canary.example", feeds, StringComparison.Ordinal);
        Assert.Contains("A canary pick", today, StringComparison.Ordinal);
        Assert.NotEmpty(factory.Logs.Lines);
        Assert.DoesNotContain(factory.Logs.Lines, line => line.Contains("canary", StringComparison.OrdinalIgnoreCase));
    }
}
