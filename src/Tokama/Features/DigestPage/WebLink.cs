namespace Tokama.Features.DigestPage;

/// <summary>Every link to a feed's address goes through here: those addresses are untrusted.</summary>
internal static class WebLink
{
    /// <summary>The normalised address of an absolute http or https link without user info, or null: show the text alone.</summary>
    public static string? Href(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https"
        && uri.Host.Length > 0
        && uri.UserInfo.Length == 0
            ? uri.AbsoluteUri
            : null;
}
