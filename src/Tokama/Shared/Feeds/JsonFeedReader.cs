using System.Text.Json;
using Tokama.Shared.Text;

namespace Tokama.Shared.Feeds;

/// <summary>JSON Feed 1.0 and 1.1. The caller catches <see cref="JsonException"/>.</summary>
internal static class JsonFeedReader
{
    private const string _versionPrefix = "https://jsonfeed.org/version/";

    public static ParsedFeed? Read(ReadOnlyMemory<byte> utf8, Uri? baseUrl)
    {
        using var document = JsonDocument.Parse(utf8, new JsonDocumentOptions
        {
            MaxDepth = 64,
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            Str(root, "version") is not { } version || !version.StartsWith(_versionPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var title = HtmlText.CleanText(Str(root, "title"), FeedParser.TitleLimit);
        var site = FeedLinks.Web(Str(root, "home_page_url"), baseUrl);
        var entries = new List<ParsedEntry>();
        if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray())
            {
                if (entries.Count >= FeedParser.MaxEntries)
                {
                    break;
                }

                if (item.ValueKind == JsonValueKind.Object)
                {
                    entries.Add(Entry(item, site ?? baseUrl));
                }
            }
        }

        return new ParsedFeed(FeedFormat.JsonFeed, title.Length == 0 ? null : title, site, entries);
    }

    private static ParsedEntry Entry(JsonElement item, Uri? baseUrl)
    {
        var author = AuthorName(item);
        return new ParsedEntry(
            Id: IdOf(item),
            Link: FeedLinks.Web(Str(item, "url"), baseUrl),
            Title: HtmlText.CleanText(Str(item, "title"), FeedParser.TitleLimit),
            Author: author.Length == 0 ? null : author,
            ContentHtml: Str(item, "content_html"),
            ContentText: Str(item, "content_text"),
            SummaryHtml: null,
            SummaryText: Str(item, "summary"),
            Published: Date(item, "date_published"),
            Updated: Date(item, "date_modified"));
    }

    private static string AuthorName(JsonElement item)
    {
        string? name = null;
        if (item.TryGetProperty("authors", out var authors) && authors.ValueKind == JsonValueKind.Array)
        {
            foreach (var first in authors.EnumerateArray())
            {
                name = first.ValueKind == JsonValueKind.Object ? Str(first, "name") : null;
                break;
            }
        }

        if (name is null && item.TryGetProperty("author", out var single) && single.ValueKind == JsonValueKind.Object)
        {
            name = Str(single, "name");
        }

        return HtmlText.CleanText(name, FeedParser.AuthorLimit);
    }

    private static string? IdOf(JsonElement item)
    {
        if (!item.TryGetProperty("id", out var id))
        {
            return null;
        }

        return id.ValueKind switch
        {
            JsonValueKind.String => Str(item, "id"),
            JsonValueKind.Number => id.GetRawText(),
            _ => null,
        };
    }

    private static DateTimeOffset? Date(JsonElement item, string name) =>
        FeedDates.TryParse(Str(item, name), out var date) ? date : null;

    /// <summary>A string property, or null when it is missing, has another type, or cannot be read (a lone surrogate escape).</summary>
    private static string? Str(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
