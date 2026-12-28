using System.Globalization;
using System.Text;
using System.Xml;
using Tokama.Shared.Feeds;
using Tokama.Shared.Text;

namespace Tokama.Features.Feeds.Opml;

/// <summary>Writes OPML 2.0: one flat list of outlines.</summary>
internal static class OpmlWriter
{
    public static byte[] Write(IEnumerable<ExportRow> rows, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,
            CheckCharacters = true,
        };

        using var buffer = new MemoryStream();
        using (var writer = XmlWriter.Create(buffer, settings))
        {
            writer.WriteStartDocument();
            writer.WriteStartElement("opml");
            writer.WriteAttributeString("version", "2.0");
            writer.WriteStartElement("head");
            writer.WriteElementString("title", "Tokama feeds");
            writer.WriteElementString("dateCreated", now.UtcDateTime.ToString("R", CultureInfo.InvariantCulture));
            writer.WriteEndElement();
            writer.WriteStartElement("body");
            foreach (var row in rows)
            {
                var title = Clean(FeedTitle.Display(row.Title, row.SiteUrl, row.Url));
                writer.WriteStartElement("outline");
                writer.WriteAttributeString("type", "rss");
                writer.WriteAttributeString("text", title);
                writer.WriteAttributeString("title", title);
                writer.WriteAttributeString("xmlUrl", Clean(row.Url));
                if (WebAddress.TryParse(row.SiteUrl, out var site))
                {
                    writer.WriteAttributeString("htmlUrl", Clean(site.AbsoluteUri));
                }

                writer.WriteEndElement();
            }

            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteEndDocument();
        }

        return buffer.ToArray();
    }

    // Drops every character XML 1.0 cannot hold; a valid surrogate pair stays.
    private static string Clean(string text)
    {
        var clean = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (XmlConvert.IsXmlChar(c))
            {
                clean.Append(c);
            }
            else if (i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], c))
            {
                clean.Append(c).Append(text[++i]);
            }
        }

        return clean.ToString();
    }
}
