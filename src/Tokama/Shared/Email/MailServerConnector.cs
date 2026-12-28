using System.Net;
using System.Net.Sockets;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.SafeHttp;

namespace Tokama.Shared.Email;

/// <summary>
/// Connects to the owner's mail server, which may be on the home network, so not through <c>SafeHttpClient</c>. The name
/// is resolved once and the socket goes to an address that was checked: MailKit gets the socket and resolves nothing.
/// </summary>
internal sealed class MailServerConnector(IDnsResolver resolver, MailTestOptions test)
{
    private const int _maxAttempts = 3;

    private static readonly TimeSpan _attemptTimeout = TimeSpan.FromSeconds(5);

    /// <exception cref="MailConnectException">No allowed address, or none answered.</exception>
    public async Task<Socket> ConnectAsync(string host, int port, MailSecurity security, CancellationToken ct)
    {
        IPAddress[] found;
        try
        {
            found = IPAddress.TryParse(host.Trim('[', ']'), out var literal) ? [literal] : await resolver.ResolveAsync(host, ct);
        }
        catch (Exception e) when (e is SocketException or ArgumentException)
        {
            throw new MailConnectException(EmailErrors.Unreachable);
        }

        if (found.Length == 0)
        {
            throw new MailConnectException(EmailErrors.Unreachable);
        }

        // Without TLS the password and the mail travel as they are, so only inside the home network.
        var allowed = found
            .Where(a => !IpRules.IsNeverAllowed(a) && (security != MailSecurity.None || IpRules.IsHomeNetwork(a)))
            .Take(_maxAttempts)
            .ToList();
        if (allowed.Count == 0)
        {
            throw new MailConnectException(EmailErrors.AddressNotAllowed);
        }

        foreach (var candidate in allowed)
        {
            var address = candidate.IsIPv4MappedToIPv6 ? candidate.MapToIPv4() : candidate;
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct);
            attempt.CancelAfter(_attemptTimeout);
            Socket? socket = null;
            var connected = false;
            try
            {
                socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                var endpoint = new IPEndPoint(address, port);
                await (test.Connect?.Invoke(socket, endpoint, attempt.Token) ?? socket.ConnectAsync(endpoint, attempt.Token));
                connected = true;
                return socket;
            }
            catch (Exception e) when (e is SocketException || (e is OperationCanceledException && !ct.IsCancellationRequested))
            {
                // The next address.
            }
            finally
            {
                if (!connected)
                {
                    socket?.Dispose();
                }
            }
        }

        throw new MailConnectException(EmailErrors.Unreachable);
    }
}

/// <summary>Why there is no connection, as a constant of <see cref="EmailErrors"/>.</summary>
internal sealed class MailConnectException(string error) : Exception(error)
{
    public string Error { get; } = error;
}
