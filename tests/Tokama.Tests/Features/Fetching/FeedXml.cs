using System.Globalization;
using System.Text;

namespace Tokama.Tests.Features.Fetching;

/// <summary>Small feed documents for the flow tests.</summary>
internal static class FeedXml
{
    public static string Rss(params (string Guid, string Title, DateTimeOffset Date)[] items) => Rss("Test feed", items);

    public static string Rss(string title, params (string Guid, string Title, DateTimeOffset Date)[] items)
    {
        var sb = new StringBuilder($"""<?xml version="1.0"?><rss version="2.0"><channel><title>{title}</title><link>https://site.example/</link>""");
        foreach (var (guid, itemTitle, date) in items)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"<item><title>{itemTitle}</title><link>https://site.example/{guid}</link><guid>{guid}</guid><pubDate>{date.ToString("R", CultureInfo.InvariantCulture)}</pubDate><description>Text of {guid}</description></item>");
        }

        return sb.Append("</channel></rss>").ToString();
    }
}
