using System.Net.Sockets;

namespace Tokama.Shared.Ai.Providers.Anthropic;

/// <summary>
/// Opens the connection with TCP keep-alive on. A non-streaming call sends no bytes while the model thinks, which can
/// be minutes, and networks drop idle connections. Replacing the SDK's handler dropped its keep-alive (its helper is
/// internal), so this copies what it does.
/// </summary>
internal static class TcpKeepAliveConnect
{
    private const int _keepAliveSeconds = 60;
    private const int _retryCount = 5;

    public static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, _keepAliveSeconds);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, _keepAliveSeconds);
            try
            {
                socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, _retryCount);
            }
            catch (SocketException)
            {
                // Not every platform allows the retry count; the other options already apply.
            }

            await socket.ConnectAsync(context.DnsEndPoint, ct).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
