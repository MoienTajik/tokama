using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Feeds.Discovery;
using Tokama.Shared.Feeds;
using Tokama.Shared.Hosting;
using Tokama.Shared.SafeHttp;

namespace Tokama.Features.Feeds;

/// <summary>
/// The feeds a user follows: add by address with discovery, list, remove with Undo, OPML import and export. Owns
/// <c>subscriptions</c> and inserts <c>feeds</c> rows; the Fetching slice owns everything else about a feed.
/// </summary>
public sealed class FeedsFeature : IFeature
{
    public void AddServices(FeatureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Services.AddSafeHttp();
        context.AddOptions<FeedsOptions>();
        context.Services.AddSingleton<FeedDiscovery>();
        context.Services.AddSingleton<UndoTokens>();
        context.Services.AddScoped<FeedStore>();
        context.Services.AddScoped<AddFeedFlow>();
        context.Services.AddScoped<IFeedCatalog, FeedCatalog>();
        context.AddNavLink("Feeds", "/feeds", 20, icon: "rss");
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/feeds/export.opml", ExportEndpoint.HandleAsync);
    }
}
