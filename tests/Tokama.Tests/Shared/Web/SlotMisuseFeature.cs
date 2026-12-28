using Tokama.Shared.Hosting;

// The namespace's last segment is the feature name (see FeatureContext.Name).
namespace Tokama.Tests.SlotMisuse;

/// <summary>A test-only feature whose registrations are supplied by the test.</summary>
public sealed class SlotMisuseFeature(Action<FeatureContext> register) : IFeature
{
    public void AddServices(FeatureContext context) => register(context);
}
