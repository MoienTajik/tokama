namespace Tokama.Features.Tags;

/// <summary>The one picker form, on the first-run Feeds page and on <c>/feeds/tags</c>.</summary>
public sealed record PickerModel(IReadOnlyList<CatalogTag> Tags, IReadOnlySet<string> Ticked, bool FirstRun);
