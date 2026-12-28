using System.Text;
using System.Text.Json;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Text;

namespace Tokama.Features.Saves;

/// <summary>
/// A request that passed validation, cleaned and cut: what is stored. Everything in it came from outside and stays
/// untrusted. Characters are Unicode code points. <c>Text</c> is null when the page has too little to keep.
/// </summary>
internal sealed record SaveContent(
    string Url, string CanonicalUrl, string Title, SaveKind Kind, short ReadMinutes, bool Truncated, string? Text, string? Segments)
{
    private const int _urlLimit = 2048;
    private const int _titleLimit = 300;
    private const int _textLimit = 100_000;
    private const int _textMinimum = 200;
    private const int _segmentLimit = 5000;
    private const int _segmentTextLimit = 1000;
    private const int _secondsLimit = 86_400;

    /// <summary>Null when the request breaks a rule.</summary>
    public static SaveContent? From(SaveRequest request)
    {
        SaveKind kind;
        switch (request.Kind)
        {
            case "page":
                kind = SaveKind.Page;
                break;
            case "video":
                kind = SaveKind.Video;
                break;
            default:
                return null;
        }

        if (request.Url is not { Length: <= _urlLimit }
            || !Shared.Text.CanonicalUrl.TryCreate(request.Url, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0
            || !Shared.Text.CanonicalUrl.CanWriteBack(uri))
        {
            return null;
        }

        // Both stored forms are escaped, so they can be longer than what was sent. The canonical one is indexed.
        var url = uri.AbsoluteUri;
        var canonical = ItemUrl.Canonical(uri)!;
        if (url.Length > _urlLimit || canonical.Length > _urlLimit)
        {
            return null;
        }

        var title = Clean(request.Title, _titleLimit);
        if (title.Length == 0)
        {
            title = PlainText.Take(uri.Host, _titleLimit);
        }

        // Whether the end is missing is read from the text as it arrived, in the extension's unit (UTF-16): it cuts at
        // exactly the cap, and cleaning removes white space, so a cut page cleans to less. Cleaning never adds text, so
        // this also covers every text that the server cuts.
        int received;
        string text;
        List<(int Offset, int Seconds)> starts = [];
        int minutes;
        if (kind == SaveKind.Page)
        {
            received = request.Text?.Length ?? 0;
            text = Clean(request.Text, int.MaxValue);
            minutes = ReadingTime.Minutes(text);
        }
        else
        {
            var segments = request.Segments ?? [];
            if (segments.Count > _segmentLimit
                || !segments.All(s => s is { T: >= 0 and <= _secondsLimit, Text: not null }
                    && PlainText.Length(s.Text) <= _segmentTextLimit))
            {
                return null;
            }

            received = string.Join(' ', segments.Select(s => s!.Text)).Length;
            text = Join(segments!, starts);
            minutes = segments.Count == 0 ? 0 : (int)DivideUp(segments[^1]!.T!.Value, 60);
        }

        text = PlainText.Take(text, _textLimit);
        var kept = PlainText.Length(text) >= _textMinimum;
        return new SaveContent(
            url, canonical, title, kind, (short)(kept ? minutes : 0), received >= _textLimit,
            kept ? text : null,
            kept && kind == SaveKind.Video
                ? JsonSerializer.Serialize(starts.Where(s => s.Offset < _textLimit).Select(s => new[] { s.Offset, s.Seconds }))
                : null);
    }

    /// <summary>The segment texts joined by one space; <paramref name="starts"/> gets where each one begins.</summary>
    private static string Join(IEnumerable<SaveSegment> segments, List<(int Offset, int Seconds)> starts)
    {
        var joined = new StringBuilder();
        var length = 0;
        foreach (var segment in segments)
        {
            var text = Clean(segment.Text, int.MaxValue);
            if (text.Length == 0)
            {
                continue;
            }

            if (joined.Length > 0)
            {
                joined.Append(' ');
                length++;
            }

            starts.Add((length, segment.T!.Value));
            joined.Append(text);
            length += PlainText.Length(text);
        }

        return joined.ToString();
    }

    // The cleaning of feed text.
    private static string Clean(string? text, int limit) => DbText.Clean(HtmlText.CleanText(text, limit))!;

    private static long DivideUp(long value, long by) => (value + by - 1) / by;
}
