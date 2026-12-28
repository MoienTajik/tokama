using Tokama.Shared.Hosting;
using Tokama.Shared.Web.Components.Nav;

namespace Tokama.Features.DigestPage;

/// <summary>The page a reader opens every day: the latest digest at <c>/today</c>. It only reads.</summary>
public sealed class DigestPageFeature : IFeature
{
    public void AddServices(FeatureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Order 10 makes it the first Main link, and so "home" for a signed-in reader (HomeLink).
        context.AddNavLink("Today", "/today", 10, NavArea.Main, "newspaper");
    }
}
