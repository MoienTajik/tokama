using System.Net;
using System.Net.Sockets;

namespace Tokama.Shared.SafeHttp;

public enum HostPlace
{
    /// <summary>Not on the own network, or not known. <see cref="SafeHttpClient"/> judges it by the ordinary rules.</summary>
    Elsewhere,

    /// <summary>On the own network: may be read once the owner allows it.</summary>
    Home,

    /// <summary>This machine, link-local or multicast: never read.</summary>
    Never,
}

/// <summary>
/// Where an address that the owner typed leads, so that the page can ask. Advice only and no guard: what may be connected
/// to is decided again for every connection. Never call it for an address that came from a feed or a page: it looks up
/// names of the own network.
/// </summary>
public sealed class HomeHostCheck
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(5);

    private readonly IDnsResolver _resolver;
    private readonly bool _allowLoopback;

    internal HomeHostCheck(IDnsResolver resolver, SafeHttpTestOptions test)
    {
        _resolver = resolver;
        _allowLoopback = test.AllowLoopbackForTests;
    }

    /// <summary>
    /// A loopback address or <c>localhost</c>, as written; nothing is looked up. For the words of a refusal.
    /// </summary>
    public static bool NamesThisMachine(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return UrlRules.TryHost(url, out var name, out var ip) && (ip is null ? UrlRules.IsThisMachine(name) : IPAddress.IsLoopback(ip));
    }

    public async Task<HostPlace> CheckAsync(Uri url, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!UrlRules.TryHost(url, out var name, out var ip))
        {
            return HostPlace.Elsewhere;
        }

        if (ip is null && UrlRules.IsThisMachine(name))
        {
            return HostPlace.Never;
        }

        if (_allowLoopback && ip is not null && IPAddress.IsLoopback(ip))
        {
            return HostPlace.Elsewhere; // a test's own server, as for SafeHttpClient
        }

        IPAddress[] found;
        if (ip is not null)
        {
            found = [ip];
        }
        else
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(_timeout);
            try
            {
                found = await _resolver.ResolveAsync(name, limit.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException or ArgumentException && !ct.IsCancellationRequested)
            {
                return HostPlace.Elsewhere;
            }
        }

        // The ordinary rules are enough: nothing to ask.
        if (UrlRules.Check(url, allowLoopback: false) is null && found.Any(a => !IpRules.IsBlocked(a)))
        {
            return HostPlace.Elsewhere;
        }

        return found.Any(IpRules.IsOwnNetwork) ? HostPlace.Home
            : found.Length > 0 && found.All(IpRules.IsNeverRead) ? HostPlace.Never
            : HostPlace.Elsewhere;
    }
}
