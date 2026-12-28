namespace Tokama.Features.Notifications;

/// <summary>The address links in emails start with: <c>http</c> or <c>https</c>, a host and a port, nothing else.</summary>
internal static class SiteAddress
{
    private const int _max = 200;

    /// <summary>Null when the text is something else.</summary>
    public static string? Read(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > _max
            || text.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '?' or '#' or '@' or '\\')
            || !Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || uri.Host.Length == 0 || uri.AbsolutePath != "/")
        {
            return null;
        }

        return uri.GetLeftPart(UriPartial.Authority);
    }

    /// <summary>Such a link opens only on the machine that runs Tokama.</summary>
    public static bool IsLocal(string address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.IsLoopback;
}
