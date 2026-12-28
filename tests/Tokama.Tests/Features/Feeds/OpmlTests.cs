using System.Net;
using System.Text;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Shared.SafeHttp;
using static Tokama.Tests.Features.Feeds.FeedsHarness;

namespace Tokama.Tests.Features.Feeds;

public sealed class OpmlTests(TestDb db) : IClassFixture<TestDb>
{
    private static string Slug() => Guid.NewGuid().ToString("N");

    private async Task<int> AllFeedsAsync()
    {
        await using var context = db.NewContext();
        return await context.Feeds.CountAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task An_import_adds_what_is_new_counts_the_rest_and_lists_what_is_not_a_web_address()
    {
        var dns = new FakeDnsResolver(FakeDnsResolver.Ips("93.184.216.34"));
        await using var factory = Factory(db, dns: dns);
        var now = factory.Clock.GetUtcNow();
        var host = $"feeds-{Slug()}.example";
        var followed = $"https://{host}/followed";
        await SeedSubscriptionAsync(db, await SeedFeedAsync(db, followed, now), now);
        var file = Opml(
        [
            $"https://{host}/a", $"https://{host}/b", $"HTTPS://{host.ToUpperInvariant()}:443/c#x", $"https://{host}/a", followed,
            "javascript:alert(1)", "feed://old.example/rss", @"C:\Users\ada\local.xml", "http://127.0.0.1/rss", "https://x.example:8443/f",
            "<script>alert(1)</script>",
        ]);
        using var client = factory.CreateSignedInClient();

        var response = await PostOpmlAsync(client, file);

        var html = await BodyAsync(response);
        var text = Text(html);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Added 3 feeds. Their newest posts will be in your next digest.", text, StringComparison.Ordinal);
        Assert.Contains("1 was already in your list.", text, StringComparison.Ordinal);
        Assert.Contains("6 addresses were left out. An import reads only from the internet.", text, StringComparison.Ordinal);
        foreach (var invalid in new[] { "javascript:alert(1)", "feed://old.example/rss", @"C:\Users\ada\local.xml", "http://127.0.0.1/rss", "https://x.example:8443/f", "<script>alert(1)</script>" })
        {
            Assert.Contains($"<span>{WebUtility.HtmlEncode(invalid)}</span>", html, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("<script>alert", html, StringComparison.Ordinal);
        // The line an operator looks for.
        Assert.Contains(factory.Logs.Lines, line => line.Contains("Feed import: 3 added", StringComparison.Ordinal));
        Assert.Equal(0, dns.Calls);
        Assert.Equal(4, (await SubscribedFeedIdsAsync(db)).Count);
        foreach (var path in new[] { "a", "b", "c" })
        {
            var feed = await FindFeedAsync(db, $"https://{host}/{path}");
            Assert.NotNull(feed);
            Assert.Null(feed.Title);
            Assert.Null(feed.SiteUrl);
            Assert.Equal(now, feed.NextFetchAt);
            Assert.Equal(FeedStatus.Active, feed.Status);
        }
    }

    [Theory]
    [InlineData("https://\u00AD.example/feed")] // the host has no ASCII form
    [InlineData("//\u202E/x")] // Uri.TryCreate throws
    public async Task An_unreadable_address_is_left_out_and_the_rest_is_imported(string bad)
    {
        await using var factory = Factory(db);
        var host = $"feeds-{Slug()}.example";
        using var client = factory.CreateSignedInClient();

        using var response = await PostOpmlAsync(client, Opml([$"https://{host}/a", bad, $"https://{host}/b"]));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = Text(await BodyAsync(response));
        Assert.Contains("Added 2 feeds.", text, StringComparison.Ordinal);
        Assert.Contains("1 address was left out. An import reads only from the internet.", text, StringComparison.Ordinal);
        Assert.Equal(2, (await SubscribedFeedIdsAsync(db)).Count);
    }

    [Fact]
    public async Task One_new_feed_is_called_it_not_them()
    {
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();

        var response = await PostOpmlAsync(client, Opml([$"https://one-{Slug()}.example/feed"]));

        Assert.Contains("Added 1 feed. Its newest posts will be in your next digest.", Text(await BodyAsync(response)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_import_stops_at_the_cap_and_says_how_many_were_skipped()
    {
        await using var factory = Factory(db);
        var now = factory.Clock.GetUtcNow();
        await SeedManyAsync(db, 195, now);
        var host = $"over-{Slug()}.example";
        using var client = factory.CreateSignedInClient();

        var response = await PostOpmlAsync(client, Opml(Enumerable.Range(1, 10).Select(i => $"https://{host}/{i}")));

        var text = Text(await BodyAsync(response));
        Assert.Contains("Added 5 feeds.", text, StringComparison.Ordinal);
        Assert.Contains("5 were skipped: you follow 200 feeds, the most allowed. Remove some to add more.", text, StringComparison.Ordinal);
        Assert.Equal(200, (await SubscribedFeedIdsAsync(db)).Count);
    }

    [Fact]
    public async Task A_file_of_501_feeds_is_read_to_500_and_says_so()
    {
        await using var factory = Factory(db, settings: new Dictionary<string, string?> { ["Feeds:Max"] = "600" });
        var host = $"many-{Slug()}.example";
        using var client = factory.CreateSignedInClient();

        var response = await PostOpmlAsync(client, Opml(Enumerable.Range(1, 501).Select(i => $"https://{host}/{i}")));

        var text = Text(await BodyAsync(response));
        Assert.Contains("Added 500 feeds.", text, StringComparison.Ordinal);
        Assert.Contains("This file has more than 500 feeds. Tokama read the first 500.", text, StringComparison.Ordinal);
        Assert.Equal(500, (await SubscribedFeedIdsAsync(db)).Count);
        Assert.Null(await FindFeedAsync(db, $"https://{host}/501"));
    }

    [Theory]
    [InlineData("xxe.opml")]
    [InlineData("billion-laughs.opml")]
    public async Task A_file_with_a_document_type_is_refused_and_nothing_is_read(string fixture)
    {
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();
        var before = await AllFeedsAsync();

        var response = await PostOpmlAsync(client, FixtureBytes(fixture));

        var body = await BodyAsync(response);
        Assert.Contains("Tokama can’t read this file. Check that it is the OPML file your reader exported.", Text(body), StringComparison.Ordinal);
        Assert.DoesNotContain("root:", body, StringComparison.Ordinal);
        Assert.Equal(before, await AllFeedsAsync());
    }

    [Fact]
    public async Task A_file_over_1_MB_an_empty_file_and_a_file_without_feeds_are_field_errors()
    {
        await using var factory = Factory(db);
        using var client = factory.CreateSignedInClient();
        var before = await AllFeedsAsync();
        var shell = "<opml version=\"2.0\"><body></body></opml>";
        var big = Encoding.UTF8.GetBytes(shell + new string(' ', 1_048_577 - shell.Length));

        var tooBig = Text(await BodyAsync(await PostOpmlAsync(client, big)));
        var empty = Text(await BodyAsync(await PostOpmlAsync(client, [])));
        var none = Text(await BodyAsync(await PostOpmlAsync(client, Encoding.UTF8.GetBytes("<opml version=\"2.0\"><body><outline text=\"Folder\"/></body></opml>"))));

        Assert.Equal(1_048_577, big.Length);
        Assert.Contains("This file is larger than 1 MB. Export fewer feeds at a time, or remove the ones you don’t read.", tooBig, StringComparison.Ordinal);
        Assert.Contains("Choose the OPML file to import.", empty, StringComparison.Ordinal);
        Assert.Contains("This file has no feeds in it. Check that it is the OPML file your reader exported.", none, StringComparison.Ordinal);
        Assert.Equal(before, await AllFeedsAsync());
    }

    [Fact]
    public async Task The_download_holds_the_followed_feeds_and_imports_back_unchanged()
    {
        await using var factory = Factory(db);
        var now = factory.Clock.GetUtcNow();
        var tag = Slug();
        var urlA1 = $"https://export-{tag}-1.example/feed";
        var urlA2 = $"https://export-{tag}-2.example/feed";
        await SeedSubscriptionAsync(db, await SeedFeedAsync(db, urlA1, now, "Alpha", "https://alpha.example/"), now);
        await SeedSubscriptionAsync(db, await SeedFeedAsync(db, urlA2, now, "Beta\u0001Two", "javascript:alert(1)"), now);
        await SeedFeedAsync(db, $"https://export-{tag}-b.example/feed", now, "Not followed");
        using var client = factory.CreateSignedInClient();

        var response = await client.GetAsync("/feeds/export.opml", TestContext.Current.CancellationToken);

        var body = await BodyAsync(response);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/x-opml", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("tokama-feeds.opml", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.True(response.Headers.CacheControl?.NoStore);
        var outlines = XDocument.Parse(body).Descendants("outline").ToList();
        Assert.Equal("2.0", XDocument.Parse(body).Root!.Attribute("version")?.Value);
        Assert.Equal([urlA1, urlA2], outlines.Select(o => (string?)o.Attribute("xmlUrl")));
        Assert.Equal(["https://alpha.example/"], outlines.Select(o => (string?)o.Attribute("htmlUrl")).Where(h => h is not null));
        Assert.DoesNotContain("javascript:", body, StringComparison.Ordinal);
        Assert.DoesNotContain('\u0001', body);
        Assert.DoesNotContain("Not followed", body, StringComparison.Ordinal);

        await using (var context = db.NewContext())
        {
            await context.Subscriptions.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        }

        var imported = await PostOpmlAsync(client, Encoding.UTF8.GetBytes(body));

        Assert.Contains("Added 2 feeds.", Text(await BodyAsync(imported)), StringComparison.Ordinal);
    }
}
