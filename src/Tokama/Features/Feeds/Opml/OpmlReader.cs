using System.Xml;
using Tokama.Shared.SafeHttp;
using Tokama.Shared.Text;

namespace Tokama.Features.Feeds.Opml;

/// <param name="Readable">False when the file is not OPML, is not well-formed XML, or has a DOCTYPE.</param>
/// <param name="Addresses">The <c>xmlUrl</c> values in document order, at most 500.</param>
/// <param name="Truncated">The file has more than 500 outlines with an <c>xmlUrl</c>; the rest were not read.</param>
internal sealed record OpmlReadResult(bool Readable, IReadOnlyList<string> Addresses, bool Truncated)
{
    public static OpmlReadResult Unreadable { get; } = new(false, [], false);
}

/// <param name="Feeds">Canonical feed addresses in file order, duplicates folded into the first.</param>
/// <param name="Invalid">The values that are not web addresses Tokama may fetch, cleaned for display.</param>
internal sealed record OpmlClassified(IReadOnlyList<string> Feeds, IReadOnlyList<string> Invalid);

/// <summary>
/// Reads the feed addresses of an OPML file. The file is untrusted: a DOCTYPE is refused (no entity is ever expanded or
/// resolved), the size is capped, and nothing is fetched.
/// </summary>
internal static class OpmlReader
{
    public static OpmlReadResult Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = FeedsLimits.OpmlMaxCharacters,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
        };

        var addresses = new List<string>();
        try
        {
            using var reader = XmlReader.Create(stream, settings);
            if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "opml")
            {
                return OpmlReadResult.Unreadable;
            }

            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || !reader.LocalName.Equals("outline", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (XmlUrl(reader) is not { } value)
                {
                    continue; // a category
                }

                if (addresses.Count == FeedsLimits.OpmlMaxOutlines)
                {
                    return new OpmlReadResult(true, addresses, Truncated: true);
                }

                addresses.Add(value);
            }
        }
        catch (XmlException)
        {
            return OpmlReadResult.Unreadable;
        }

        return new OpmlReadResult(true, addresses, Truncated: false);
    }

    /// <summary>Sorts the values into feeds to follow and values to show back as invalid.</summary>
    public static OpmlClassified Classify(IEnumerable<string> addresses)
    {
        ArgumentNullException.ThrowIfNull(addresses);
        var feeds = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var invalid = new List<string>();
        foreach (var raw in addresses)
        {
            var value = raw.Trim();
            if (WebAddress.TryParse(value, out var url) && SafeUrl.IsFetchable(url))
            {
                var canonical = CanonicalUrl.ForFeed(url);
                if (seen.Add(canonical))
                {
                    feeds.Add(canonical);
                }
            }
            else
            {
                invalid.Add(HtmlText.CleanText(value, FeedsLimits.InvalidShownMax));
            }
        }

        return new OpmlClassified(feeds, invalid);
    }

    // The xmlUrl attribute of the outline the reader is on, matched without regard to case; null when it has none.
    private static string? XmlUrl(XmlReader reader)
    {
        if (!reader.HasAttributes)
        {
            return null;
        }

        string? value = null;
        while (reader.MoveToNextAttribute())
        {
            if (reader.LocalName.Equals("xmlUrl", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(reader.Value))
            {
                value = reader.Value;
            }
        }

        reader.MoveToElement();
        return value;
    }
}
