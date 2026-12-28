using System.Globalization;
using Tokama.Shared.Text;

namespace Tokama.Features.Icons;

/// <summary>Which addresses of a site are tried for its icon: the best link the page declares, then <c>/favicon.ico</c>.</summary>
internal static class IconLinks
{
    private const int _maxSize = 512;

    public static bool IsIcon(HtmlLink link) => IsTouchIcon(link) || link.HasRel("icon");

    /// <summary>At most two addresses.</summary>
    /// <param name="page">The page's icon links.</param>
    /// <param name="pageUrl">The address the page was finally served from.</param>
    public static IReadOnlyList<Uri> Candidates(HtmlLinkList page, Uri pageUrl)
    {
        // A touch icon has a ground of its own, so it reads in both themes. Then the larger size, then the page's order.
        var declared = page.Links
            .Where(link => !"image/svg+xml".Equals(link.Type?.Trim(), StringComparison.OrdinalIgnoreCase))
            .Select(link => (Link: link, Size: Size(link.Sizes)))
            .Where(c => c.Size is not null)
            .OrderByDescending(c => IsTouchIcon(c.Link))
            .ThenByDescending(c => c.Size)
            .Select(c => page.TryResolve(c.Link.Href, out var url) ? url : null)
            .FirstOrDefault(url => url is not null && !url.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase));

        var favicon = Favicon(pageUrl);
        return declared is null || declared == favicon ? [favicon] : [declared, favicon];
    }

    /// <summary><c>/favicon.ico</c> at the address's scheme, host and port, without user info.</summary>
    public static Uri Favicon(Uri pageUrl) =>
        new(pageUrl.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped) + "/favicon.ico");

    private static bool IsTouchIcon(HtmlLink link) => link.HasRel("apple-touch-icon") || link.HasRel("apple-touch-icon-precomposed");

    /// <summary>The largest declared side up to 512; 0 without a size or with <c>any</c>; null when every size is above 512.</summary>
    private static int? Size(string? sizes)
    {
        var numbers = new List<int>();
        foreach (var token in (sizes ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var cross = token.IndexOf('x', StringComparison.OrdinalIgnoreCase);
            if (cross > 0 && int.TryParse(token.AsSpan(0, cross), NumberStyles.None, CultureInfo.InvariantCulture, out var side))
            {
                numbers.Add(side);
            }
        }

        if (numbers.Count == 0)
        {
            return 0;
        }

        var usable = numbers.Where(n => n <= _maxSize).ToList();
        return usable.Count == 0 ? null : usable.Max();
    }
}
