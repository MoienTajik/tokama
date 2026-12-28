using System.Text.Json;

namespace Tokama.Features.Books;

/// <summary>
/// How the list, the file and the notice read <c>books.content</c>. A damaged row, or one of an older shape, must not
/// close the page, so it reads as null.
/// </summary>
internal static class StoredContent
{
    /// <param name="sources">The numbers of the book's sources: the content may name no other.</param>
    public static BookContent? TryRead(string? json, IReadOnlySet<int> sources)
    {
        if (json is null)
        {
            return null;
        }

        BookContent content;
        try
        {
            content = BookContent.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }

        // The serializer refuses a null property, but not a null in a list.
        var whole = content.Chapters.All(c => c is not null
            && c.Blocks.All(b => b is not null && Holds(b, sources))
            && c.Full.All(f => f is not null && sources.Contains(f.Source)));
        return whole ? content : null;
    }

    private static bool Holds(BookBlock block, IReadOnlySet<int> sources) =>
        (block.Quote is null ? block.Text is not null && block.Sources is not null : block.Source is not null)
        && (block.Sources?.All(sources.Contains) ?? true)
        && (block.Source is not { } one || sources.Contains(one));
}
