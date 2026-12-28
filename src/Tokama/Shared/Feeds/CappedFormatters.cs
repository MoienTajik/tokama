using System.ServiceModel.Syndication;
using System.Xml;

namespace Tokama.Shared.Feeds;

/// <summary>
/// RSS 2.0 reader that stops after <see cref="FeedParser.MaxEntries"/> items. Telling the formatter that not all items
/// were read makes it stop reading the stream, so a 50,000-item document is never fully built.
/// </summary>
internal sealed class CappedRss20FeedFormatter : Rss20FeedFormatter
{
    private int _count;

    protected override IEnumerable<SyndicationItem> ReadItems(XmlReader reader, SyndicationFeed feed, out bool areAllItemsRead)
    {
        var items = new List<SyndicationItem>();
        areAllItemsRead = true;
        while (reader.IsStartElement("item", string.Empty))
        {
            if (_count >= FeedParser.MaxEntries)
            {
                areAllItemsRead = false;
                break;
            }

            items.Add(ReadItem(reader, feed));
            _count++;
        }

        return items;
    }
}

/// <inheritdoc cref="CappedRss20FeedFormatter"/>
internal sealed class CappedAtom10FeedFormatter : Atom10FeedFormatter
{
    private const string _atomNamespace = "http://www.w3.org/2005/Atom";

    private int _count;

    protected override IEnumerable<SyndicationItem> ReadItems(XmlReader reader, SyndicationFeed feed, out bool areAllItemsRead)
    {
        var items = new List<SyndicationItem>();
        areAllItemsRead = true;
        while (reader.IsStartElement("entry", _atomNamespace))
        {
            if (_count >= FeedParser.MaxEntries)
            {
                areAllItemsRead = false;
                break;
            }

            items.Add(ReadItem(reader, feed));
            _count++;
        }

        return items;
    }
}
