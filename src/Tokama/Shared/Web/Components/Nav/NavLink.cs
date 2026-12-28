namespace Tokama.Shared.Web.Components.Nav;

/// <param name="Label">The link text.</param>
/// <param name="Href">A path on this site.</param>
/// <param name="Order">Sort key within the area.</param>
/// <param name="Area">Where the link shows.</param>
/// <param name="Icon">A Lucide name from <c>Icons</c>.</param>
/// <param name="Flag">An <see cref="INavFlag"/> type. Only for <see cref="NavArea.Settings"/> links.</param>
public sealed record NavLink(string Label, string Href, int Order, NavArea Area, string? Icon = null, Type? Flag = null);
