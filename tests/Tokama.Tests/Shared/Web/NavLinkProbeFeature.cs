using Tokama.Shared.Hosting;
using Tokama.Shared.Web.Components.Nav;

// The namespace's last segment is the feature name (see FeatureContext.Name).
namespace Tokama.Tests.NavLinkProbe;

/// <summary>A test-only feature that registers one link, to prove the registration rules.</summary>
public sealed class NavLinkProbeFeature(NavArea area, string? icon) : IFeature
{
    public void AddServices(FeatureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.AddNavLink("Probe", "/probe", 1, area, icon);
    }
}
