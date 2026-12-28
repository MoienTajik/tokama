using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.SafeHttp;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Feeds;

internal static partial class FeedsHarness
{
    /// <summary>
    /// The real web host with SafeHttp allowed to reach loopback addresses (the local test server) and an optional
    /// DNS fake. Redirects are not followed, so a test sees the 302 itself.
    /// </summary>
    public static TokamaWebFactory Factory(
        TestDb db, bool allowLoopback = true, IDnsResolver? dns = null, IReadOnlyDictionary<string, string?>? settings = null)
    {
        var factory = new TokamaWebFactory(db.ConnectionString, settings, testServices: services =>
        {
            if (allowLoopback)
            {
                services.AddSingleton(new SafeHttpTestOptions { AllowLoopbackForTests = true });
            }

            if (dns is not null)
            {
                services.AddSingleton(dns);
            }
        });
        factory.ClientOptions.AllowAutoRedirect = false;
        return factory;
    }

    public static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Features", "Feeds", "Fixtures", name));

    public static byte[] FixtureBytes(string name) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Features", "Feeds", "Fixtures", name));

    public static async Task<long> SeedFeedAsync(
        TestDb db, string url, DateTimeOffset now, string? title = null, string? siteUrl = null, FeedStatus status = FeedStatus.Active,
        string? lastErrorKind = null, int consecutiveErrors = 0, DateTimeOffset? lastFetchedAt = null,
        TimeSpan? fetchInterval = null)
    {
        await using var context = db.NewContext();
        var feed = new Feed
        {
            Url = url,
            Title = title,
            SiteUrl = siteUrl,
            Status = status,
            LastErrorKind = lastErrorKind,
            ConsecutiveErrors = consecutiveErrors,
            LastFetchedAt = lastFetchedAt,
            NextFetchAt = now,
            FetchInterval = fetchInterval ?? TimeSpan.FromHours(1),
            CreatedAt = now,
        };
        context.Feeds.Add(feed);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return feed.Id;
    }

    public static async Task SeedSubscriptionAsync(TestDb db, long feedId, DateTimeOffset now)
    {
        await using var context = db.NewContext();
        context.Subscriptions.Add(new Subscription { FeedId = feedId, CreatedAt = now });
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Follows <paramref name="count"/> new feeds, to come near the cap.</summary>
    public static async Task SeedManyAsync(TestDb db, int count, DateTimeOffset now)
    {
        await using var context = db.NewContext();
        var prefix = Guid.NewGuid().ToString("N");
        var feeds = Enumerable.Range(0, count)
            .Select(i => new Feed
            {
                Url = $"https://seed-{prefix}-{i}.example/feed",
                Status = FeedStatus.Active,
                NextFetchAt = now,
                FetchInterval = TimeSpan.FromHours(1),
                CreatedAt = now,
            })
            .ToList();
        context.Feeds.AddRange(feeds);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        context.Subscriptions.AddRange(feeds.Select(f => new Subscription { FeedId = f.Id, CreatedAt = now }));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public static async Task SeedItemAsync(TestDb db, long feedId, DateTimeOffset publishedAt, DateTimeOffset now)
    {
        await using var context = db.NewContext();
        context.Items.Add(new Item
        {
            FeedId = feedId,
            Guid = Guid.NewGuid().ToString("N"),
            Title = "A post",
            Text = "Text",
            PublishedAt = publishedAt,
            FirstSeenAt = now,
        });
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public static async Task<List<long>> SubscribedFeedIdsAsync(TestDb db)
    {
        await using var context = db.NewContext();
        return await context.Subscriptions.Select(s => s.FeedId).ToListAsync(TestContext.Current.CancellationToken);
    }

    public static async Task<int> FeedCountAsync(TestDb db, string url)
    {
        await using var context = db.NewContext();
        return await context.Feeds.CountAsync(f => f.Url == url, TestContext.Current.CancellationToken);
    }

    public static async Task<Feed?> FindFeedAsync(TestDb db, string url)
    {
        await using var context = db.NewContext();
        return await context.Feeds.AsNoTracking().SingleOrDefaultAsync(f => f.Url == url, TestContext.Current.CancellationToken);
    }

    /// <summary>The antiforgery token of the form on <paramref name="path"/>, which also sets the antiforgery cookie.</summary>
    public static async Task<string> TokenAsync(HttpClient client, string path)
    {
        var html = await client.GetStringAsync(path, TestContext.Current.CancellationToken);
        var match = TokenField().Match(html);
        Assert.True(match.Success, $"No antiforgery token on {path}.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    public static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string path, params (string Name, string Value)[] fields) =>
        await PostFormAsync(client, "/feeds", path, fields);

    /// <summary>Posts a form with the token of the form on <paramref name="tokenPage"/>.</summary>
    public static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string tokenPage, string path, params (string Name, string Value)[] fields)
    {
        var token = await TokenAsync(client, tokenPage);
        var all = fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value))
            .Append(new KeyValuePair<string, string>("__RequestVerificationToken", token));
        return await client.PostAsync(path, new FormUrlEncodedContent(all), TestContext.Current.CancellationToken);
    }

    public static async Task<HttpResponseMessage> PostOpmlAsync(HttpClient client, byte[] file)
    {
        var token = await TokenAsync(client, "/feeds/import");
        using var content = new MultipartFormDataContent
        {
            { new StringContent(token), "__RequestVerificationToken" },
            { new ByteArrayContent(file), "file", "feeds.opml" },
        };
        return await client.PostAsync("/feeds/import", content, TestContext.Current.CancellationToken);
    }

    public static Task<string> BodyAsync(HttpResponseMessage response) =>
        response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

    /// <summary>The text of the page, tags removed and entities decoded, whitespace collapsed.</summary>
    public static string Text(string html) =>
        Whitespace().Replace(WebUtility.HtmlDecode(Tags().Replace(html, " ")), " ").Trim();

    public static byte[] Opml(IEnumerable<string> feedUrls)
    {
        var xml = new StringBuilder("<?xml version=\"1.0\"?><opml version=\"2.0\"><head><title>t</title></head><body>");
        foreach (var url in feedUrls)
        {
            xml.Append("<outline type=\"rss\" text=\"t\" xmlUrl=\"").Append(WebUtility.HtmlEncode(url)).Append("\"/>");
        }

        return Encoding.UTF8.GetBytes(xml.Append("</body></opml>").ToString());
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenField();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
