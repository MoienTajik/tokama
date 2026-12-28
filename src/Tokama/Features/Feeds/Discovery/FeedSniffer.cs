using System.Text;
using System.Text.Json;
using System.Xml;
using Tokama.Shared.Text;

namespace Tokama.Features.Feeds.Discovery;

internal enum FeedKind
{
    None,
    Rss,
    Rdf,
    Atom,
    Json,
}

internal readonly record struct SniffResult(FeedKind Kind, string? Title, string? SiteUrl)
{
    public static SniffResult NotAFeed { get; } = new(FeedKind.None, null, null);

    public bool IsFeed => Kind != FeedKind.None;
}

/// <summary>
/// Decides from the bytes whether a response body is a feed. The content type is ignored: servers label feeds
/// <c>text/html</c> and pages <c>application/xml</c>, so only the body can tell.
/// </summary>
internal static class FeedSniffer
{
    private const string _rdfNamespace = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private const string _rss10Namespace = "http://purl.org/rss/1.0/";
    private const string _atomNamespace = "http://www.w3.org/2005/Atom";
    private const string _jsonFeedVersionPrefix = "https://jsonfeed.org/version/";

    /// <param name="body">The response body.</param>
    /// <param name="feedUrl">The address it was served from; a relative site link resolves against it.</param>
    public static SniffResult Sniff(ReadOnlyMemory<byte> body, Uri feedUrl)
    {
        ArgumentNullException.ThrowIfNull(feedUrl);
        var span = body.Span;
        var start = 0;
        if (span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            start = 3;
        }

        while (start < span.Length && span[start] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            start++;
        }

        if (start >= span.Length)
        {
            return SniffResult.NotAFeed;
        }

        return span[start] switch
        {
            // Whitespace before the XML declaration is an error for the parser, so it is cut here. A UTF-16 document
            // (byte order mark FE FF or FF FE) goes in whole.
            (byte)'<' => SniffXml(body[start..], feedUrl),
            0xFE or 0xFF => SniffXml(body, feedUrl),
            (byte)'{' => SniffJson(body[start..], feedUrl),
            _ => SniffResult.NotAFeed,
        };
    }

    private static SniffResult SniffXml(ReadOnlyMemory<byte> body, Uri feedUrl)
    {
        // Ignore, not Prohibit: RSS 0.91 files carry a DOCTYPE. Ignore skips the internal subset, so no entity is ever
        // expanded and no external one is resolved; a reference to an undeclared entity is an XmlException.
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            MaxCharactersInDocument = 20_000_000,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
        };

        try
        {
            using var stream = new MemoryStream(body.ToArray(), writable: false);
            using var reader = XmlReader.Create(stream, settings);
            if (reader.MoveToContent() != XmlNodeType.Element)
            {
                return SniffResult.NotAFeed;
            }

            var kind = (reader.LocalName, reader.NamespaceURI) switch
            {
                ("rss", "") => FeedKind.Rss,
                ("RDF", _rdfNamespace) => FeedKind.Rdf,
                ("feed", _atomNamespace) => FeedKind.Atom,
                _ => FeedKind.None,
            };
            if (kind == FeedKind.None)
            {
                return SniffResult.NotAFeed;
            }

            var (title, site) = kind == FeedKind.Atom ? ReadAtomHead(reader) : ReadChannelHead(reader);
            return new SniffResult(kind, CleanTitle(title), CleanSite(site, feedUrl));
        }
        catch (XmlException)
        {
            return SniffResult.NotAFeed;
        }
    }

    // rss/channel/{title,link} and RDF/channel/{title,link}. Forward only; stops at the first item.
    private static (string? Title, string? Link) ReadChannelHead(XmlReader reader)
    {
        string? title = null;
        string? link = null;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == 1 && reader.LocalName == "channel")
            {
                break;
            }

            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (reader.LocalName == "item")
            {
                break;
            }

            if (reader.Depth != 2 || reader.NamespaceURI is not ("" or _rss10Namespace))
            {
                continue;
            }

            if (title is null && reader.LocalName == "title")
            {
                title = ReadText(reader);
            }
            else if (link is null && reader.LocalName == "link")
            {
                link = ReadText(reader);
            }

            if (title is not null && link is not null)
            {
                break;
            }
        }

        return (title, link);
    }

    // feed/title and the first feed/link with rel="alternate" or no rel. Forward only; stops at the first entry.
    private static (string? Title, string? Link) ReadAtomHead(XmlReader reader)
    {
        string? title = null;
        string? link = null;
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.NamespaceURI != _atomNamespace)
            {
                continue;
            }

            if (reader.LocalName == "entry")
            {
                break;
            }

            if (reader.Depth != 1)
            {
                continue;
            }

            if (title is null && reader.LocalName == "title")
            {
                title = ReadText(reader);
            }
            else if (link is null && reader.LocalName == "link" &&
                     reader.GetAttribute("rel") is null or "alternate" &&
                     reader.GetAttribute("href") is { Length: > 0 } href)
            {
                link = href;
            }

            if (title is not null && link is not null)
            {
                break;
            }
        }

        return (title, link);
    }

    // All text inside the element, nested markup dropped. Leaves the reader on the element's end tag.
    private static string ReadText(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            return "";
        }

        // No ReadSubtree: it registers a namespace address again for every child that uses a prefix declared outside, which
        // costs the address length times the number of children.
        var text = new StringBuilder();
        var depth = reader.Depth;
        while (reader.Read() && reader.Depth > depth)
        {
            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace)
            {
                text.Append(reader.Value);
            }
        }

        return text.ToString();
    }

    private static SniffResult SniffJson(ReadOnlyMemory<byte> body, Uri feedUrl)
    {
        try
        {
            using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 64 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.String ||
                version.GetString() is not { } text || !text.StartsWith(_jsonFeedVersionPrefix, StringComparison.Ordinal))
            {
                return SniffResult.NotAFeed;
            }

            return new SniffResult(
                FeedKind.Json,
                CleanTitle(StringProperty(root, "title")),
                CleanSite(StringProperty(root, "home_page_url"), feedUrl));
        }
        catch (JsonException)
        {
            return SniffResult.NotAFeed;
        }
    }

    private static string? StringProperty(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // Drops control and format characters, U+0000 included (Postgres rejects it).
    private static string? CleanTitle(string? raw)
    {
        var cleaned = HtmlText.CleanText(raw, FeedsLimits.TitleMax);
        return cleaned.Length == 0 ? null : cleaned;
    }

    // Only an absolute http or https address is kept, so a javascript: site link never reaches the database.
    private static string? CleanSite(string? raw, Uri feedUrl)
    {
        if (string.IsNullOrWhiteSpace(raw) || !CanonicalUrl.TryCreate(feedUrl, raw.Trim(), out var site))
        {
            return null;
        }

        return WebAddress.TryParse(site.AbsoluteUri, out var web) ? web.AbsoluteUri : null;
    }
}
