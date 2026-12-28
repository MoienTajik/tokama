using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Fetching.Pages;
using Tokama.Shared.Feeds;
using Tokama.Shared.Hosting;
using Tokama.Shared.SafeHttp;

namespace Tokama.Features.Fetching;

/// <summary>
/// Keeps every followed feed fresh: claims due feeds, fetches each through SafeHttp, parses it and stores new items.
/// Owns <c>items</c>; on <c>feeds</c> it writes fetch state, <c>title</c>, <c>site_url</c> and
/// <c>url</c>, and it moves subscriptions after a permanent redirect. It also owns
/// <c>item_pages</c>: the article pages of teaser feeds, read by <c>PageWorker</c>.
/// </summary>
public sealed class FetchingFeature : IFeature
{
    public void AddServices(FeatureContext context)
    {
        context.Services.AddSafeHttp();
        context.AddOptions<FetchingOptions>();
        context.Services.AddSingleton<FeedParse>(FeedParser.Parse);
        context.Services.AddSingleton<HostThrottle>();
        context.Services.AddSingleton<FeedFetcher>();
        context.Services.AddSingleton<FeedStore>();
        context.Services.AddSingleton<FetchRunner>();
        context.AddWorker<FetchWorker>();

        context.Services.AddSingleton<PageStore>();
        context.Services.AddSingleton<PageHosts>();
        context.Services.AddSingleton<PageRunner>();
        context.AddWorker<PageWorker>();
    }
}
