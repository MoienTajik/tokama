using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using MimeKit;

namespace Tokama.Tests.Fakes;

public enum FakeSmtpTls
{
    /// <summary>Plain, and no STARTTLS on offer.</summary>
    Plain,

    /// <summary>Plain, with STARTTLS on offer.</summary>
    StartTls,

    /// <summary>TLS from the start.</summary>
    Implicit,
}

/// <summary>
/// A mail server on 127.0.0.1, at the SMTP boundary. It records every command and every message whose end it got, also
/// one it then refuses. <see cref="Respond"/> changes its answers.
/// </summary>
public sealed class FakeSmtp : IDisposable
{
    /// <summary>A <see cref="Respond"/> answer: close the connection without one.</summary>
    public const string Close = "close";

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stopped = new();
    private readonly List<string> _commands = [];
    private readonly List<MimeMessage> _messages = [];
    private readonly FakeSmtpTls _tls;
    private readonly X509Certificate2? _certificate;
    private int _connections;

    public FakeSmtp(FakeSmtpTls tls = FakeSmtpTls.Plain, X509Certificate2? certificate = null)
    {
        (_tls, _certificate) = (tls, certificate);
        _listener.Start();
        _ = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>
    /// Asked with <c>CONNECT</c> (the greeting), each command's verb and <c>.</c> (the end of a message). Null keeps the
    /// usual answer; <see cref="Close"/> closes; an empty text says nothing and waits.
    /// </summary>
    public Func<string, string?>? Respond { get; set; }

    /// <summary>Closes the connection after this many bytes of a message.</summary>
    public int? CutAfter { get; set; }

    public bool OffersAuth { get; set; } = true;

    /// <summary>Offers what large providers offer: <c>SIZE</c>, <c>PIPELINING</c> and <c>CHUNKING</c>.</summary>
    public bool OffersExtensions { get; set; }

    public int Connections => Volatile.Read(ref _connections);

    public IReadOnlyList<string> Commands => Copy(_commands);

    public IReadOnlyList<MimeMessage> Messages => Copy(_messages);

    public void Dispose()
    {
        _stopped.Cancel();
        _listener.Stop();
        _stopped.Dispose();
    }

    private static T[] Copy<T>(List<T> list)
    {
        lock (list)
        {
            return [.. list];
        }
    }

    private async Task AcceptAsync()
    {
        var ct = _stopped.Token;
        while (true)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(ct);
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }

            Interlocked.Increment(ref _connections);
            _ = Task.Run(() => ServeAsync(client, ct), CancellationToken.None);
        }
    }

    private async Task ServeAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                Stream stream = client.GetStream();
                if (_tls == FakeSmtpTls.Implicit)
                {
                    stream = await SecureAsync(stream, ct);
                }

                await TalkAsync(stream, ct);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or System.Security.Authentication.AuthenticationException)
            {
                // The client went away.
            }
        }
    }

    private async Task<Stream> SecureAsync(Stream plain, CancellationToken ct)
    {
        var secure = new SslStream(plain);
        await secure.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = _certificate }, ct);
        return secure;
    }

    private async Task TalkAsync(Stream stream, CancellationToken ct)
    {
        var secured = _tls == FakeSmtpTls.Implicit;
        if (!await AnswerAsync(stream, "CONNECT", "220 fake ready", ct))
        {
            return;
        }

        var lines = new Lines(stream);
        while (await lines.ReadAsync(ct) is { } line)
        {
            lock (_commands)
            {
                _commands.Add(line);
            }

            var verb = line.Split(' ', 2)[0].ToUpperInvariant();
            var usual = verb switch
            {
                "EHLO" => string.Join("\r\n", Extensions(secured)),
                "STARTTLS" => "220 go ahead",
                "AUTH" => "235 2.7.0 ok",
                "DATA" => "354 end with a dot",
                "QUIT" => "221 bye",
                _ => "250 ok",
            };
            var reply = Respond?.Invoke(verb) ?? usual;
            if (!await SendAsync(stream, reply, ct) || verb == "QUIT")
            {
                return;
            }

            if (verb == "STARTTLS" && reply.StartsWith("220", StringComparison.Ordinal))
            {
                stream = await SecureAsync(stream, ct);
                lines = new Lines(stream);
                secured = true;
            }
            else if (verb == "DATA" && reply.StartsWith("354", StringComparison.Ordinal)
                && !await ReceiveAsync(stream, lines, ct))
            {
                return;
            }
        }
    }

    private IEnumerable<string> Extensions(bool secured)
    {
        List<string> lines = ["fake"];
        if (_tls == FakeSmtpTls.StartTls && !secured)
        {
            lines.Add("STARTTLS");
        }

        if (OffersAuth)
        {
            lines.Add("AUTH PLAIN");
        }

        lines.Add("8BITMIME");
        if (OffersExtensions)
        {
            lines.AddRange(["SIZE 35882577", "PIPELINING", "CHUNKING"]);
        }

        return lines.Select((l, i) => (i == lines.Count - 1 ? "250 " : "250-") + l);
    }

    private async Task<bool> ReceiveAsync(Stream stream, Lines lines, CancellationToken ct)
    {
        using var message = new MemoryStream();
        while (await lines.ReadAsync(ct) is { } line)
        {
            if (line == ".")
            {
                message.Position = 0;
                var parsed = await MimeMessage.LoadAsync(new MemoryStream(message.ToArray()), ct);
                lock (_messages)
                {
                    _messages.Add(parsed);
                }

                return await AnswerAsync(stream, ".", "250 queued", ct);
            }

            message.Write(Encoding.Latin1.GetBytes((line.StartsWith('.') ? line[1..] : line) + "\r\n"));
            if (CutAfter is { } cut && message.Length >= cut)
            {
                return false;
            }
        }

        return false;
    }

    private Task<bool> AnswerAsync(Stream stream, string asked, string usual, CancellationToken ct) =>
        SendAsync(stream, Respond?.Invoke(asked) ?? usual, ct);

    private static async Task<bool> SendAsync(Stream stream, string reply, CancellationToken ct)
    {
        if (reply == Close)
        {
            return false;
        }

        if (reply.Length == 0)
        {
            await Task.Delay(Timeout.Infinite, ct);
        }

        await stream.WriteAsync(Encoding.ASCII.GetBytes(reply + "\r\n"), ct);
        return true;
    }

    /// <summary>
    /// Reads lines from a stream. Reading ahead is safe at STARTTLS: the client starts the handshake only after our answer,
    /// and the stream under TLS gets a reader of its own.
    /// </summary>
    private sealed class Lines(Stream stream)
    {
        private readonly byte[] _buffer = new byte[64 * 1024];
        private int _from;
        private int _to;

        public async Task<string?> ReadAsync(CancellationToken ct)
        {
            using var line = new MemoryStream();
            while (true)
            {
                var end = Array.IndexOf(_buffer, (byte)'\n', _from, _to - _from);
                line.Write(_buffer, _from, (end < 0 ? _to : end) - _from);
                if (end >= 0)
                {
                    _from = end + 1;
                    return Encoding.Latin1.GetString(line.GetBuffer(), 0, (int)line.Length).TrimEnd('\r');
                }

                (_from, _to) = (0, await stream.ReadAsync(_buffer, ct));
                if (_to == 0)
                {
                    return null;
                }
            }
        }
    }
}
