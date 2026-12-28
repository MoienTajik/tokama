using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Tokama.Shared.Feeds;
using Tokama.Shared.Text;

namespace Tokama.Features.Fetching;

/// <summary>Turns parsed entries into rows for <c>items</c>. Pure: the same feed and time give the same rows.</summary>
internal static class ItemMapper
{
    /// <summary>
    /// A feed that lists more entries than this keeps only the newest ones in the database, and the older ones are never
    /// backfilled on a later fetch: they would land in followers' digest windows late. A digest sends the model at most 25
    /// items per feed, so this is not the limit that matters.
    /// </summary>
    public const int MaxItemsPerFetch = 200;

    private const int _guidLimit = 500;
    private const int _textLimit = 5_000; // a digest reads the first 3,000 characters, and nothing else reads the text
    private const int _textBytes = 8_000; // UTF-8 on disk; still more than 2,000 characters in any script

    public static IReadOnlyList<NewItem> Map(ParsedFeed feed, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(feed);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var unique = new List<(ParsedEntry Entry, string Guid)>();
        foreach (var entry in feed.Entries)
        {
            var guid = GuidOf(entry);
            if (seen.Add(guid))
            {
                unique.Add((entry, guid));
            }
        }

        // A stable sort: entries with no date go last, in document order.
        return unique
            .OrderByDescending(x => x.Entry.Published ?? x.Entry.Updated)
            .Take(MaxItemsPerFetch)
            .Select(x => Item(x.Entry, x.Guid, now))
            .OfType<NewItem>()
            .ToList();
    }

    private static string GuidOf(ParsedEntry entry)
    {
        // Only the parsed date, never the first-seen fallback: otherwise every fetch would make new items.
        var raw = !string.IsNullOrWhiteSpace(entry.Id) ? entry.Id.Trim()
            : entry.Link is not null ? entry.Link.AbsoluteUri
            : Hex(entry.Title + "\n" + ((entry.Published ?? entry.Updated)?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture) ?? ""));
        var guid = DbText.Clean(raw)!;
        return PlainText.Length(guid) > _guidLimit ? Hex(guid) : guid;
    }

    private static NewItem? Item(ParsedEntry entry, string guid, DateTimeOffset now)
    {
        var link = entry.Link;
        var url = link is { IsAbsoluteUri: true, Scheme: "http" or "https", UserInfo.Length: 0 } && link.AbsoluteUri.Length <= FetchSchedule.MaxUrlLength
            ? link.AbsoluteUri
            : null;
        var canonical = url is null ? null : ItemUrl.Canonical(link);
        var title = DbText.Clean(entry.Title) ?? "";
        var text = Cut(DbText.Clean(Text(entry)) ?? "");
        if (title.Length == 0 && text.Length == 0 && url is null)
        {
            return null;
        }

        var published = entry.Published ?? entry.Updated ?? now;
        if (published > now + TimeSpan.FromHours(1))
        {
            published = now;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(PlainText.CollapseSpace(title.ToLowerInvariant()) + "\n" + text));
        return new NewItem(guid, url, DbText.Clean(canonical), DbText.Clean(entry.Author), title, text, published.ToUniversalTime(), hash);
    }

    private static string Text(ParsedEntry entry)
    {
        foreach (var candidate in new Func<string>[]
        {
            () => HtmlText.HtmlToText(entry.ContentHtml, _textLimit),
            () => HtmlText.CleanText(entry.ContentText, _textLimit),
            () => HtmlText.HtmlToText(entry.SummaryHtml, _textLimit),
            () => HtmlText.CleanText(entry.SummaryText, _textLimit),
        })
        {
            if (candidate() is { Length: > 0 } text)
            {
                return text;
            }
        }

        return "";
    }

    /// <summary>At most <see cref="_textBytes"/> in UTF-8: whole characters, and "…" where something was cut.</summary>
    private static string Cut(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) <= _textBytes)
        {
            return text;
        }

        var room = _textBytes - Encoding.UTF8.GetByteCount("…");
        var length = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            room -= rune.Utf8SequenceLength;
            if (room < 0)
            {
                break;
            }

            length += rune.Utf16SequenceLength;
        }

        return string.Concat(text.AsSpan(0, length), "…");
    }

    private static string Hex(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
