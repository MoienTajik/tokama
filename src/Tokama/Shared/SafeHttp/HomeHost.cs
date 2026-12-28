using System.Net;

namespace Tokama.Shared.SafeHttp;

/// <summary>
/// One host and port on the owner's own network that the owner allowed. Exactly this name or address, and this port:
/// two names of one machine are two of these. Only a feed the owner typed may be read with it, see
/// <see cref="SafeRequestOptions.Home"/>.
/// </summary>
public sealed record HomeHost
{
    /// <param name="host">As <see cref="Of"/> wrote it: lower case, punycode, no dot at the end, no brackets.</param>
    /// <param name="port">1 to 65535.</param>
    /// <exception cref="ArgumentException">A host in another form, or a port outside: it would match no address.</exception>
    public HomeHost(string host, int port)
    {
        ArgumentException.ThrowIfNullOrEmpty(host);
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
        if (!IsNormalForm(host))
        {
            throw new ArgumentException("Not the form that HomeHost.Of writes.", nameof(host));
        }

        Host = host;
        Port = port;
    }

    public string Host { get; }

    public int Port { get; }

    /// <summary>Null when the address has no usable host.</summary>
    public static HomeHost? Of(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return url.Port > 0 && Read(url) is { } host && IsNormalForm(host) ? new HomeHost(host, url.Port) : null;
    }

    public bool Matches(Uri url) => Of(url) == this;

    /// <summary>What a person reads: <c>tokama.local:8080</c>, <c>[fd00::5]:8080</c>.</summary>
    public override string ToString() =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Bracketed(Host)}:{Port}");

    private static string? Read(Uri url) => UrlRules.TryHost(url, out var name, out var ip) ? ip?.ToString() ?? name : null;

    private static bool IsNormalForm(string host) =>
        Uri.TryCreate($"http://{Bracketed(host)}/", UriKind.Absolute, out var url) && Read(url) == host;

    private static string Bracketed(string host) => host.Contains(':', StringComparison.Ordinal) ? $"[{host}]" : host;
}
