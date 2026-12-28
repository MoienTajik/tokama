using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Hosting;
using Tokama.Shared.SafeHttp;
using Tokama.Shared.Web;
using Tokama.Shared.Web.Components.Favicon;

namespace Tokama.Features.Icons;

/// <summary>
/// The site icons of feeds. A worker gets them from the sites and owns <c>feed_icons</c>; the pages show Tokama's own
/// copy, so a reader's browser never asks the site.
/// </summary>
public sealed class IconsFeature : IFeature
{
    public void AddServices(FeatureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Services.AddSafeHttp();
        context.Services.AddSingleton<IconStore>();
        context.Services.AddSingleton<IconFetcher>();
        context.Services.AddSingleton<IconRunner>();
        context.AddWorker<IconWorker>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet(FaviconAddress.Route, IconEndpoint.HandleAsync).WithMetadata(new SandboxedResponse());
    }
}
