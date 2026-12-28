using System.Text.Json;

namespace Tokama.Features.Tags;

/// <summary>One tag as <c>starter-tags.json</c> writes it.</summary>
public sealed record TagEntry(string Key, string Label, string Description, string Topics, IReadOnlyList<string> Feeds);

/// <summary>
/// The format of <c>starter-tags.json</c>: <c>{"tags": [ {key, label, description, topics, feeds} ]}</c>. Reading is
/// strict: an unknown, repeated, missing or null property makes the file unreadable.
/// </summary>
public static class TagFile
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerOptions.Strict)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = 8,
    };

    private sealed record Document(IReadOnlyList<TagEntry> Tags);

    /// <exception cref="InvalidOperationException">It is not this format; the message says where.</exception>
    public static IReadOnlyList<TagEntry> Read(ReadOnlySpan<byte> utf8)
    {
        // Editors on Windows write a byte order mark; the reader does not take one.
        if (utf8.StartsWith("\uFEFF"u8))
        {
            utf8 = utf8[3..];
        }

        const string broken = "starter-tags.json is not in the format of the starter tags";
        try
        {
            return JsonSerializer.Deserialize<Document>(utf8, _json)?.Tags
                ?? throw new InvalidOperationException(broken + ".");
        }
        catch (JsonException e)
        {
            // The reader counts lines from 0.
            throw new InvalidOperationException($"{broken}: line {e.LineNumber + 1}, at {e.Path}.", e);
        }
    }
}
