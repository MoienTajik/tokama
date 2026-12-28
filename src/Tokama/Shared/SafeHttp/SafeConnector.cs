using System.Net;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;

namespace Tokama.Shared.SafeHttp;

/// <summary>
/// The connect-time guard. It resolves the host once per connection, filters the answer, and opens a socket only to an
/// address that passed the filter, so DNS rebinding cannot slip a private address past the URL checks.
/// </summary>
internal sealed class SafeConnector
{
    internal const int MaxConnectAttempts = 3;

    internal static readonly HttpRequestOptionsKey<HomeHost> HomeKey = new("tokama.home");

    internal static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(3);

    private readonly IDnsResolver _resolver;
    private readonly bool _allowLoopback;
    private readonly bool _forHome;
    private readonly TimeSpan _attemptTimeout;
    private readonly Func<Socket, IPEndPoint, CancellationToken, ValueTask> _connect;

    /// <param name="connect">Test seam for the socket connect; null uses the real one.</param>
    /// <param name="attemptTimeout">Test seam for the per-attempt limit; null uses <see cref="AttemptTimeout"/>.</param>
    internal SafeConnector(
        IDnsResolver resolver,
        bool allowLoopback,
        Func<Socket, IPEndPoint, CancellationToken, ValueTask>? connect = null,
        TimeSpan? attemptTimeout = null,
        bool forHome = false)
    {
        _forHome = forHome;
        _resolver = resolver;
        _allowLoopback = allowLoopback;
        _attemptTimeout = attemptTimeout ?? AttemptTimeout;
        _connect = connect ?? ((socket, endpoint, ct) => socket.ConnectAsync(endpoint, ct));
    }

    internal static SocketsHttpHandler CreateHandler(IDnsResolver resolver, SafeHttpTestOptions test) =>
        CreateHandler(new SafeConnector(resolver, test.AllowLoopbackForTests, Route(test)));

    /// <summary>
    /// The handler for requests with a <see cref="HomeHost"/>. Its connections are used once: the check runs when a
    /// connection is made, so one that stayed open would carry a later request past it.
    /// </summary>
    internal static SocketsHttpHandler CreateHomeHandler(IDnsResolver resolver, SafeHttpTestOptions test)
    {
        var handler = CreateHandler(new SafeConnector(resolver, test.AllowLoopbackForTests, Route(test), forHome: true));
        handler.PooledConnectionLifetime = TimeSpan.Zero;
        return handler;
    }

    private static Func<Socket, IPEndPoint, CancellationToken, ValueTask>? Route(SafeHttpTestOptions test) =>
        test.RouteForTests is { } route ? (socket, endpoint, ct) => socket.ConnectAsync(route(endpoint), ct) : null;

    internal static SocketsHttpHandler CreateHandler(SafeConnector connector) =>
        new()
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            UseCookies = false, // no cookie jar shared between users' fetches
            ActivityHeadersPropagator = null, // no traceparent, tracestate or baggage to a host the user chose
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectCallback = connector.ConnectAsync,
        };

    /// <param name="ownNetwork">
    /// The request has the owner's permission: then only the own network, never the internet. Else whoever controls an
    /// allowed name could answer from the internet, choose a path by a redirect, and move the name to the router.
    /// </param>
    internal static IReadOnlyList<IPAddress> Allowed(
        IReadOnlyList<IPAddress> candidates, int port, bool allowLoopback, bool ownNetwork = false) =>
        [.. candidates.Where(a =>
            (ownNetwork ? IpRules.IsOwnNetwork(a) : !IpRules.IsBlocked(a) && port is 80 or 443)
            || (allowLoopback && IPAddress.IsLoopback(a)))];

    internal async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var host = context.DnsEndPoint.Host;
        var port = context.DnsEndPoint.Port;
        if (host.EndsWith('.'))
        {
            host = host[..^1];
        }

        // One resolution per connection.
        IReadOnlyList<IPAddress> candidates = IPAddress.TryParse(host.Trim('[', ']'), out var literal)
            ? [literal]
            : await _resolver.ResolveAsync(host, ct).ConfigureAwait(false);

        // The second line of defence: SafeHttpClient sends only a matching request this way.
        var ownNetwork = _forHome
            && context.InitialRequestMessage.Options.TryGetValue(HomeKey, out var home)
            && context.InitialRequestMessage.RequestUri is { } url && home.Matches(url) && url.Port == port;
        var attempts = Allowed(candidates, port, _allowLoopback, ownNetwork).Take(MaxConnectAttempts).ToList();
        if (attempts.Count == 0)
        {
            throw new SafeHttpBlockedException("No allowed address for the host.");
        }

        SocketException? lastSocketError = null;
        foreach (var candidate in attempts)
        {
            var address = candidate.IsIPv4MappedToIPv6 ? candidate.MapToIPv4() : candidate;
            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            attemptCts.CancelAfter(_attemptTimeout);
            Socket? socket = null;
            try
            {
                socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await _connect(socket, new IPEndPoint(address, port), attemptCts.Token).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                socket?.Dispose(); // this attempt timed out; try the next address
            }
            catch (SocketException e)
            {
                socket?.Dispose();
                lastSocketError = e;
            }
            catch
            {
                socket?.Dispose();
                throw;
            }
        }

        if (lastSocketError is not null)
        {
            ExceptionDispatchInfo.Capture(lastSocketError).Throw();
        }

        throw new TimeoutException();
    }
}
