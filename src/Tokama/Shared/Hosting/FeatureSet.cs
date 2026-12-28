namespace Tokama.Shared.Hosting;

/// <summary>The features that are enabled. Read once at startup.</summary>
public sealed class FeatureSet
{
    private readonly HashSet<string> _names;

    public FeatureSet(IReadOnlyList<IFeature> enabled)
    {
        Enabled = enabled;
        _names = enabled.Select(FeatureContext.NameOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<IFeature> Enabled { get; }

    public bool IsEnabled(string name) => _names.Contains(name);
}
