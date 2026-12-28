using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace Tokama.Shared.Email;

/// <summary>What only a test changes. The app registers it empty.</summary>
internal sealed class MailTestOptions
{
    /// <summary>Certificate authorities a test server's certificate may come from. The name and the dates still count.</summary>
    public X509Certificate2Collection Roots { get; } = [];

    /// <summary>The time for one email, instead of 30 or 120 seconds.</summary>
    public TimeSpan? Timeout { get; set; }

    /// <summary>The port where a server expects TLS from the start, so STARTTLS there gets no greeting.</summary>
    public int ImplicitTlsPort { get; set; } = 465;

    /// <summary>Instead of connecting the socket.</summary>
    public Func<Socket, IPEndPoint, CancellationToken, ValueTask>? Connect { get; set; }
}
