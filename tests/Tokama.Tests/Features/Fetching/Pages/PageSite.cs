using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Fetching.Pages;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Fetching.Pages;

/// <summary>
/// Fake sites on every name: <c>http://any.name/feed/a</c> is a teaser feed whose links are <c>/p/a1</c> and so on, and
/// every other address answers as <see cref="Answer"/> says.
/// </summary>
internal sealed class PageSite : IAsyncDisposable
{
    public static readonly string Long = string.Concat(Enumerable.Repeat("Alpha beta gamma delta. ", 60));

    private LocalHttpServer _server = null!;

    /// <summary>What was asked, as <c>host/path</c>, in order. Feeds are not in it.</summary>
    public ConcurrentQueue<string> Asked { get; } = new();

    /// <summary>The answer to a page and to robots.txt. The default: no robots.txt, and a long article.</summary>
    public Func<HttpContext, Task> Answer { get; set; } = context =>
        context.Request.Path == "/robots.txt" ? Status(context, 404) : Html(context, $"<article><p>{Long}</p></article>");

    public int Port => _server.Port;

    public IEnumerable<string> Pages => Asked.Where(a => !a.EndsWith("/robots.txt", StringComparison.Ordinal));

    public static async Task<PageSite> StartAsync()
    {
        var site = new PageSite();
        var feeds = new ConcurrentDictionary<string, string>();
        site._server = await LocalHttpServer.StartAsync(app => app.Use(async (HttpContext context, RequestDelegate _) =>
        {
            if (context.Request.Path.StartsWithSegments("/feed"))
            {
                context.Response.ContentType = "application/rss+xml";
                await context.Response.WriteAsync(site.Feed(context.Request));
                return;
            }

            site.Asked.Enqueue(context.Request.Host.Host + context.Request.Path);
            await site.Answer(context);
        }));
        return site;
    }

    /// <summary>The items of the next read of a feed: how many, and the start of their numbers.</summary>
    public (int First, int Count) Items { get; set; } = (1, 6);

    /// <summary>Where the links of the feeds lead, with <c>{feed}</c> and <c>{n}</c>. The default: the feed's own host.</summary>
    public string Link { get; set; } = "http://{host}/p/{feed}{n}";

    public string Text { get; set; } = "A teaser.";

    private string Feed(HttpRequest request)
    {
        var name = request.Path.Value!.Split('/')[^1];
        var items = new StringBuilder();
        for (var n = Items.First; n < Items.First + Items.Count; n++)
        {
            var link = Link.Replace("{host}", request.Host.Host, StringComparison.Ordinal)
                .Replace("{feed}", name, StringComparison.Ordinal)
                .Replace("{n}", n.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            var date = FetchHarness.Start.AddDays(-30).AddMinutes(n).ToString("R", CultureInfo.InvariantCulture);
            items.Append(CultureInfo.InvariantCulture,
                $"<item><title>Post {n}</title><link>{link}</link><guid>{name}-{n}</guid><pubDate>{date}</pubDate><description>{Text}</description></item>");
        }

        return $"""<?xml version="1.0"?><rss version="2.0"><channel><title>Feed</title>{items}</channel></rss>""";
    }

    public static Task Status(HttpContext context, int status)
    {
        context.Response.StatusCode = status;
        return Task.CompletedTask;
    }

    public static Task Html(HttpContext context, string html, string contentType = "text/html; charset=utf-8")
    {
        context.Response.ContentType = contentType;
        return context.Response.WriteAsync(html);
    }

    public static Task Redirect(HttpContext context, string to)
    {
        context.Response.Redirect(to);
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    public static PageRunner Runner(FetchHarness h) => h.Host.Services.GetRequiredService<PageRunner>();

    public static async Task RunPagesAsync(FetchHarness h)
    {
        var runner = Runner(h);
        for (var i = 0; i < 20 && await runner.RunOnceAsync(TestContext.Current.CancellationToken); i++)
        {
        }
    }

    public static async Task<List<ItemPage>> RowsAsync(TestDb db, long? feed = null)
    {
        await using var context = db.NewContext();
        return await context.ItemPages.AsNoTracking().Where(p => feed == null || p.FeedId == feed)
            .OrderBy(p => p.ItemId).ToListAsync(TestContext.Current.CancellationToken);
    }
}
