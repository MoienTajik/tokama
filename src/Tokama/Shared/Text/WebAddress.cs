namespace Tokama.Shared.Text;

/// <summary>A web address that came from outside: a feed or a site.</summary>
public static class WebAddress
{
    public const int UrlMax = 2048;

    /// <summary>An absolute http or https address without user info, with a host that can be written back, at most <see cref="UrlMax"/> characters.</summary>
    public static bool TryParse(string? text, out Uri url)
    {
        url = null!;
        if (string.IsNullOrWhiteSpace(text) || text.Length > UrlMax ||
            !CanonicalUrl.TryCreate(text.Trim(), UriKind.Absolute, out var parsed))
        {
            return false;
        }

        if (!CanonicalUrl.CanWriteBack(parsed) || parsed.AbsoluteUri.Length > UrlMax)
        {
            return false;
        }

        url = parsed;
        return true;
    }
}
