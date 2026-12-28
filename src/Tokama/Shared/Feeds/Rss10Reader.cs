using System.Text;
using System.Xml;
using Tokama.Shared.Text;

namespace Tokama.Shared.Feeds;

/// <summary>
/// RSS 1.0 (RDF). System.ServiceModel.Syndication does not read it. The reader is on <c>rdf:RDF</c>. Fields are read
/// with the XmlReader and no tree is built, so nesting depth costs nothing. The caller catches <see cref="XmlException"/>.
/// </summary>
internal static class Rss10Reader
{
    private const string _rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private const string _rss = "http://purl.org/rss/1.0/";
    private const string _content = "http://purl.org/rss/1.0/modules/content/";
    private const string _dublinCore = "http://purl.org/dc/elements/1.1/";

    public static ParsedFeed Read(XmlReader reader, Uri? baseUrl)
    {
        string? title = null;
        Uri? site = null;
        var entries = new List<ParsedEntry>();
        if (!reader.IsEmptyElement)
        {
            var depth = reader.Depth;
            reader.Read();
            while (!reader.EOF && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth))
            {
                if (reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == _rss && reader.LocalName == "channel")
                {
                    using (var channel = reader.ReadSubtree())
                    {
                        channel.Read(); // onto the channel element
                        (title, site) = ReadChannel(channel, baseUrl);
                    }

                    reader.Read();
                }
                else if (reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == _rss && reader.LocalName == "item")
                {
                    if (entries.Count >= FeedParser.MaxEntries)
                    {
                        break;
                    }

                    using (var item = reader.ReadSubtree())
                    {
                        entries.Add(ReadItem(item, baseUrl));
                    }

                    reader.Read();
                }
                else if (reader.NodeType == XmlNodeType.Element)
                {
                    reader.Skip();
                }
                else
                {
                    reader.Read();
                }
            }
        }

        return new ParsedFeed(FeedFormat.Rss10, title, site, entries);
    }

    private static (string? Title, Uri? Site) ReadChannel(XmlReader channel, Uri? baseUrl)
    {
        string? title = null;
        Uri? site = null;
        EachChild(channel, child =>
        {
            if (child.NamespaceURI != _rss)
            {
                return false;
            }

            switch (child.LocalName)
            {
                case "title":
                    var text = HtmlText.HtmlToText(ReadText(child), FeedParser.TitleLimit);
                    title = text.Length == 0 ? null : text;
                    return true;
                case "link":
                    site = FeedLinks.Web(ReadText(child), baseUrl);
                    return true;
                default:
                    return false;
            }
        });
        return (title, site);
    }

    private static ParsedEntry ReadItem(XmlReader item, Uri? baseUrl)
    {
        string? link = null, title = null, description = null, encoded = null, date = null, creator = null;
        item.Read(); // onto the item element itself
        var id = item.GetAttribute("about", _rdf);
        EachChild(item, child =>
        {
            switch (child.NamespaceURI, child.LocalName)
            {
                case (_rss, "link"):
                    link = ReadText(child);
                    return true;
                case (_rss, "title"):
                    title = ReadText(child);
                    return true;
                case (_rss, "description"):
                    description = ReadText(child);
                    return true;
                case (_content, "encoded"):
                    encoded = ReadText(child);
                    return true;
                case (_dublinCore, "date"):
                    date = ReadText(child);
                    return true;
                case (_dublinCore, "creator"):
                    creator = ReadText(child);
                    return true;
                default:
                    return false;
            }
        });

        var author = HtmlText.HtmlToText(creator, FeedParser.AuthorLimit);
        return new ParsedEntry(
            Id: id,
            Link: FeedLinks.Web(link, baseUrl),
            Title: HtmlText.HtmlToText(title, FeedParser.TitleLimit),
            Author: author.Length == 0 ? null : author,
            ContentHtml: encoded,
            ContentText: null,
            SummaryHtml: description,
            SummaryText: null,
            Published: FeedDates.TryParse(date, out var published) ? published : null,
            Updated: null);
    }

    /// <summary>
    /// Calls <paramref name="handle"/> for each element directly inside the element a <c>ReadSubtree</c> reader holds.
    /// <paramref name="handle"/> returns true after it has read the element (<see cref="ReadText"/> moves past it); an
    /// element it declines is skipped whole.
    /// </summary>
    private static void EachChild(XmlReader subtree, Func<XmlReader, bool> handle)
    {
        subtree.Read(); // onto the first node inside the element, or the end
        while (!subtree.EOF && subtree.NodeType != XmlNodeType.EndElement)
        {
            if (subtree.NodeType != XmlNodeType.Element)
            {
                subtree.Read();
            }
            else if (!handle(subtree))
            {
                subtree.Skip();
            }
        }
    }

    /// <summary>The text of the current element, and every descendant's text, in document order. Moves past the element.</summary>
    private static string ReadText(XmlReader reader)
    {
        var text = new StringBuilder();
        using (var sub = reader.ReadSubtree())
        {
            while (sub.Read())
            {
                if (sub.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                {
                    text.Append(sub.Value);
                }
            }
        }

        reader.Read();
        return text.ToString();
    }
}
