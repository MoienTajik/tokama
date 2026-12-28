namespace Tokama.Shared.Web.Styling;

/// <summary>One stylesheet of the styles tree. <paramref name="Path"/> looks like <c>Styles/Features/Feeds/feeds.css</c>.</summary>
public sealed record StyleFile(string Path, string Css);
