using AngleSharp.Html.Parser.Tokens;

namespace Tokama.Shared.Text;

/// <summary>One <c>link</c> tag of a page, its attributes as the page wrote them.</summary>
public sealed record HtmlLink(string Rel, string Href, string? Type, string? Title, string? Sizes)
{
    /// <summary>Whether <c>rel</c> holds this token.</summary>
    public bool HasRel(string token) =>
        Rel.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Any(t => t.Equals(token, StringComparison.OrdinalIgnoreCase));
}

/// <param name="BaseUrl">What the page's addresses are resolved against.</param>
/// <param name="Links">In the order of the page.</param>
public sealed record HtmlLinkList(Uri BaseUrl, IReadOnlyList<HtmlLink> Links)
{
    /// <summary>False for an address that cannot be read or is not http or https: it is dropped before any request.</summary>
    public bool TryResolve(string href, out Uri url)
    {
        url = null!;
        return CanonicalUrl.TryCreate(BaseUrl, href.Trim(), out var resolved) && WebAddress.TryParse(resolved.AbsoluteUri, out url);
    }
}

/// <summary>The <c>link</c> tags of an HTML page from outside.</summary>
public static class HtmlLinks
{
    private static readonly string[] _attributes = ["href", "rel", "type", "title", "sizes"];

    /// <param name="html">The page body.</param>
    /// <param name="pageUrl">The address the page was finally served from.</param>
    /// <param name="maxBytes">What is read of the page.</param>
    /// <param name="wanted">Which links are kept.</param>
    /// <returns>No link at all for a page too broken to be read.</returns>
    public static HtmlLinkList Read(ReadOnlyMemory<byte> html, Uri pageUrl, int maxBytes, Func<HtmlLink, bool> wanted)
    {
        ArgumentNullException.ThrowIfNull(pageUrl);
        ArgumentNullException.ThrowIfNull(wanted);

        if (HtmlTokens.Read(html[..Math.Min(html.Length, maxBytes)], _attributes, text: false, () => new Visitor(wanted)) is not { } page)
        {
            return new(pageUrl, []); // a page this broken has no links to trust, those before the break included
        }

        // The length limit of WebAddress matters here: every link is resolved against this address.
        var baseUrl = pageUrl;
        if (page.BaseHref is { } baseHref && new HtmlLinkList(pageUrl, []).TryResolve(baseHref, out var resolvedBase))
        {
            baseUrl = resolvedBase;
        }

        return new(baseUrl, page.Links);
    }

    /// <summary>The first <c>base</c> address and the wanted links.</summary>
    private sealed class Visitor(Func<HtmlLink, bool> wanted) : IHtmlVisitor
    {
        private int _templates; // what a template holds is not part of the page

        public string? BaseHref { get; private set; }

        public List<HtmlLink> Links { get; } = [];

        public void Start(HtmlTagToken tag)
        {
            switch (tag.Name)
            {
                case "template":
                    _templates++;
                    break;
                case "base" when _templates == 0:
                    BaseHref ??= HtmlTokens.Value(tag, "href");
                    break;
                case "link" when _templates == 0 && HtmlTokens.Value(tag, "href") is { Length: > 0 } href:
                    var link = new HtmlLink(
                        HtmlTokens.Value(tag, "rel") ?? "", href, HtmlTokens.Value(tag, "type"), HtmlTokens.Value(tag, "title"), HtmlTokens.Value(tag, "sizes"));
                    if (wanted(link))
                    {
                        Links.Add(link);
                    }

                    break;
            }
        }

        public void End(string name)
        {
            if (name == "template" && _templates > 0)
            {
                _templates--;
            }
        }

        public void Text(string text)
        {
        }
    }
}
