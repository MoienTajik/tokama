using Microsoft.AspNetCore.Mvc.ApplicationModels;

namespace Tokama.Shared.Hosting;

/// <summary>
/// Removes the routes of every page under <c>/Features/&lt;X&gt;/</c> when feature X is not enabled in this host.
/// </summary>
internal sealed class DisabledFeaturePagesConvention(FeatureSet features) : IPageRouteModelConvention
{
    private const string _prefix = "/Features/";

    public void Apply(PageRouteModel model)
    {
        if (!model.RelativePath.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var rest = model.RelativePath[_prefix.Length..];
        var slash = rest.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0 && !features.IsEnabled(rest[..slash]))
        {
            model.Selectors.Clear();
        }
    }
}
