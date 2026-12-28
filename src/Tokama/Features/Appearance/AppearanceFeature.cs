using Microsoft.AspNetCore.Routing;
using Tokama.Features.Appearance.Components.ThemeMenu;
using Tokama.Shared.Hosting;
using Tokama.Shared.Web.Slots;

namespace Tokama.Features.Appearance;

/// <summary>The theme menu in the header. The choice is a cookie in the browser; nothing is stored in the database.</summary>
public sealed class AppearanceFeature : IFeature
{
    public void AddServices(FeatureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.AddSlot<ThemeMenuViewComponent>(PageSlots.LayoutHeaderEnd, signedOutToo: true);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => ThemeEndpoint.Map(endpoints);
}
