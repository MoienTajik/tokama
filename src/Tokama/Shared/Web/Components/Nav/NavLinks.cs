using Tokama.Shared.Web.Components.Icon;

namespace Tokama.Shared.Web.Components.Nav;

/// <summary>The links features add with <c>FeatureContext.AddNavLink</c>. Filled while the host starts, read by <c>tk-nav</c>.</summary>
public sealed class NavLinks
{
    private readonly List<NavLink> _links = [];

    internal void Add(NavLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (!link.Href.StartsWith('/') || link.Href.StartsWith("//", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Nav link '{link.Label}' must point to a path on this site, but is '{link.Href}'.");
        }

        if (link.Flag is not null)
        {
            if (link.Area != NavArea.Settings)
            {
                throw new InvalidOperationException($"Nav link '{link.Label}' has a flag, but only {NavArea.Settings} links may have one.");
            }

            if (!typeof(INavFlag).IsAssignableFrom(link.Flag))
            {
                throw new InvalidOperationException($"Nav link '{link.Label}' has flag type {link.Flag}, which is not an {nameof(INavFlag)}.");
            }
        }

        if (link.Icon is null || !Icons.Has(link.Icon))
        {
            throw new InvalidOperationException($"{link.Area} nav link '{link.Label}' needs a known icon, but has '{link.Icon}'.");
        }

        _links.Add(link);
    }

    /// <summary>The links of <paramref name="area"/>, by order and then label.</summary>
    public IReadOnlyList<NavLink> For(NavArea area) =>
        [.. _links.Where(l => l.Area == area).OrderBy(l => l.Order).ThenBy(l => l.Label, StringComparer.Ordinal)];

    /// <summary>True for the exact path or a path under <paramref name="href"/>.</summary>
    internal static bool IsCurrent(string path, string href) =>
        path.Equals(href, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(href + "/", StringComparison.OrdinalIgnoreCase);
}
