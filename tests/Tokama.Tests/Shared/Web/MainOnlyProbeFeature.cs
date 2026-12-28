using Tokama.Shared.Hosting;
using Tokama.Tests.ShellProbe;

// The namespace's last segment is the feature name (see FeatureContext.Name).
namespace Tokama.Tests.MainOnlyProbe;

/// <summary>A test-only feature with Main links and no Settings links.</summary>
public sealed class MainOnlyProbeFeature : IFeature
{
    public void AddServices(FeatureContext context) => MainLinks.Add(context);
}
