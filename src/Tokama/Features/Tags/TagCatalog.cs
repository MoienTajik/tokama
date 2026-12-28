namespace Tokama.Features.Tags;

/// <summary>A starter tag. <see cref="Feeds"/> are canonical addresses.</summary>
public sealed record CatalogTag(string Key, string Label, string Description, string Topics, IReadOnlyList<string> Feeds);

/// <summary>
/// The starter tags the app ships with, in the order of the file. Read once when the host starts, never from disk or
/// from the network; an update of Tokama brings a new list.
/// </summary>
public sealed class TagCatalog
{
    private const string _resource = "Tokama.Features.Tags.starter-tags.json";

    /// <exception cref="InvalidOperationException">The tags break a rule of <see cref="TagRules"/>.</exception>
    public TagCatalog(IReadOnlyList<TagEntry> file)
    {
        var problems = TagRules.Check(file);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException("The starter tags break a rule. " + string.Join(' ', problems));
        }

        Tags = [.. file.Select(TagRules.Clean).Select(t => new CatalogTag(
            t.Key, t.Label, t.Description, t.Topics, [.. t.Feeds.Select(f => TagRules.Canonical(f)!)]))];
    }

    public IReadOnlyList<CatalogTag> Tags { get; }

    /// <summary>The list of the file that is built into the library.</summary>
    public static TagCatalog Embedded()
    {
        using var stream = typeof(TagCatalog).Assembly.GetManifestResourceStream(_resource)!;
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return new TagCatalog(TagFile.Read(bytes.ToArray()));
    }
}
