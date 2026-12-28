using Tokama.Features.Onboarding.Components.OnboardingStrip;
using Tokama.Shared.Hosting;
using Tokama.Shared.Web.Slots;

namespace Tokama.Features.Onboarding;

/// <summary>
/// The setup strip that leads a new reader to the first digest. It owns no table, page or endpoint and writes nothing:
/// each step is the owning slice's own page.
/// </summary>
public sealed class OnboardingFeature : IFeature
{
    public void AddServices(FeatureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.AddSlot<OnboardingStripViewComponent>(PageSlots.LayoutBanner);
    }
}
