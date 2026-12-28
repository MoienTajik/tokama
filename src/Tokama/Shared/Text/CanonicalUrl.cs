using System.Diagnostics.CodeAnalysis;

namespace Tokama.Shared.Text;

/// <summary>One stored form for a feed address, so the same feed is never stored twice.</summary>
public static class CanonicalUrl
{
    /// <summary>
    /// <c>Uri.TryCreate</c> for text from outside. <c>Uri.TryCreate</c> throws, instead of returning false, when the host of
    /// <c>//host/x</c> or <c>\\host\x</c> is only a direction mark (U+202E).
    /// </summary>
    public static bool TryCreate(string? text, UriKind kind, [NotNullWhen(true)] out Uri? uri)
    {
        try
        {
            return Uri.TryCreate(text, kind, out uri);
        }
        catch (IndexOutOfRangeException)
        {
            uri = null;
            return false;
        }
    }

    /// <inheritdoc cref="TryCreate(string?, UriKind, out Uri?)"/>
    public static bool TryCreate(Uri baseUrl, string? text, [NotNullWhen(true)] out Uri? uri)
    {
        try
        {
            return Uri.TryCreate(baseUrl, text, out uri);
        }
        catch (IndexOutOfRangeException)
        {
            uri = null;
            return false;
        }
    }

    /// <summary>
    /// True when <see cref="ForFeed"/> takes the address and what it writes parses again. <see cref="Uri"/> accepts hosts
    /// for which this is false: some have no ASCII form, others come out as <c>.</c> or <c>a..b</c>.
    /// </summary>
    public static bool CanWriteBack(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        try
        {
            return Uri.TryCreate(ForFeed(url), UriKind.Absolute, out _);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// Lowercase scheme, lowercase host (punycode for an IDN, brackets kept for IPv6), no default port, no fragment.
    /// Path and query stay as <see cref="Uri"/> gives them, and tracking parameters stay: a feed address's query can be
    /// its identity or a private token. An empty path becomes <c>/</c>.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The address is not an absolute http or https URL, it has user info, or its host has no ASCII form.
    /// </exception>
    public static string ForFeed(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri || url.Scheme is not ("http" or "https") || url.UserInfo.Length > 0)
        {
            throw new ArgumentException("A feed address must be an absolute http or https URL without user info.", nameof(url));
        }

        string host;
        try
        {
            host = url.IdnHost.ToLowerInvariant();
        }
        catch (UriFormatException e)
        {
            // Uri accepts some hosts, a lone soft hyphen for one, and fails only here.
            throw new ArgumentException("The host of the address has no ASCII form.", nameof(url), e);
        }

        if (url.HostNameType == UriHostNameType.IPv6)
        {
            host = "[" + host.Trim('[', ']') + "]";
        }

        var port = url.IsDefaultPort ? "" : ":" + url.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return $"{url.Scheme}://{host}{port}{url.PathAndQuery}";
    }
}
