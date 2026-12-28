using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Extensions.Logging;
using MimeKit;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Email;
using Tokama.Tests.Fakes;
using Tokama.Tests.Shared.Ai;
using Tokama.Tests.Shared.SafeHttp;

namespace Tokama.Tests.Shared.Email;

/// <summary>The sender against a server at the SMTP boundary: what each failure is, and what never leaves or is logged.</summary>
public sealed class SmtpEmailSenderTests : IDisposable
{
    private const string _host = "mail.example.test";

    private const string _password = "canary-password";

    private static readonly DateTimeOffset _now = DateTimeOffset.UtcNow;

    internal static readonly X509Certificate2 TestAuthority = Authority();

    private readonly MailTestOptions _test = new() { Timeout = TimeSpan.FromSeconds(10) };

    private readonly CapturingLoggerProvider _logs = new();

    private readonly ILoggerFactory _loggers;

    private readonly List<IPEndPoint> _connected = [];

    private IPAddress[] _resolved = [IPAddress.Loopback];

    public SmtpEmailSenderTests()
    {
        _loggers = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Trace).AddProvider(_logs));
        _test.Roots.Add(TestAuthority);
        _test.Connect = (socket, endpoint, ct) =>
        {
            _connected.Add(endpoint);
            return socket.ConnectAsync(endpoint, ct);
        };
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _loggers.Dispose();
        _logs.Dispose();
    }

    [Theory]
    [InlineData("MAIL", "550 5.7.1 canary-words", EmailOutcome.Failed, "sender_refused")]
    [InlineData("MAIL", "450 4.7.1 canary-words", EmailOutcome.Retry, "sender_refused")]
    [InlineData("MAIL", "552 5.3.4 canary-words", EmailOutcome.Failed, "refused")]
    [InlineData("MAIL", "530 5.7.0 canary-words", EmailOutcome.Failed, "sign_in_refused")]
    [InlineData("RCPT", "550 5.1.1 canary-words", EmailOutcome.Failed, "recipient_refused")]
    [InlineData("RCPT", "450 4.2.1 canary-words", EmailOutcome.Retry, "recipient_refused")]
    [InlineData("DATA", "554 5.7.1 canary-words", EmailOutcome.Failed, "refused")]
    [InlineData(".", "554 5.6.0 canary-words", EmailOutcome.Failed, "refused")]
    [InlineData(".", "451 4.3.0 canary-words", EmailOutcome.Retry, "refused")]
    [InlineData(".", FakeSmtp.Close, EmailOutcome.Failed, "unclear")]
    [InlineData(".", "", EmailOutcome.Failed, "unclear")]
    [InlineData("AUTH", "535 5.7.8 canary-words", EmailOutcome.Failed, "sign_in_refused")]
    [InlineData("AUTH", "454 4.7.0 canary-words", EmailOutcome.Retry, "sign_in_refused")]
    [InlineData("MAIL", FakeSmtp.Close, EmailOutcome.Retry, "unreachable")]
    [InlineData("MAIL", "", EmailOutcome.Retry, "timeout")]
    [InlineData("CONNECT", "", EmailOutcome.Retry, "timeout")]
    public async Task An_answer_or_its_absence_is_one_result(string at, string reply, EmailOutcome outcome, string error)
    {
        using var smtp = new FakeSmtp();
        smtp.Respond = asked => asked == at ? reply : null;
        if (reply.Length == 0)
        {
            _test.Timeout = TimeSpan.FromSeconds(1);
        }

        var result = await SendAsync(Server(smtp, userName: "tokama"));

        Assert.Equal((outcome, error), (result.Outcome, result.ErrorName));
        NothingSecretIsLogged();
    }

    // What large providers offer changes how MailKit talks: the size up front, and several commands at once.
    [Theory]
    [InlineData(null, EmailOutcome.Sent, null)]
    [InlineData("RCPT", EmailOutcome.Failed, "recipient_refused")]
    [InlineData(".", EmailOutcome.Failed, "unclear")]
    public async Task A_server_with_extensions_gives_the_same_results(string? at, EmailOutcome outcome, string? error)
    {
        using var smtp = new FakeSmtp { OffersExtensions = true };
        smtp.Respond = asked => (at, asked) switch
        {
            ("RCPT", "RCPT") => "550 5.1.1 no such user",
            ("RCPT", "DATA") => "554 5.5.1 no valid recipients",
            (".", ".") => FakeSmtp.Close,
            _ => null,
        };
        var book = new EmailAttachment("book.epub", RandomNumberGenerator.GetBytes(1_000_000));

        var result = await SendAsync(Server(smtp), Message() with { Attachment = book });

        Assert.Equal((outcome, error), (result.Outcome, result.ErrorName));
        Assert.Contains(smtp.Commands, c => c.StartsWith("MAIL", StringComparison.Ordinal) && c.Contains("SIZE=", StringComparison.Ordinal));
        Assert.Equal(at == "RCPT" ? 0 : 1, smtp.Messages.Count);
    }

    [Theory]
    [InlineData(MailSecurity.Starttls, FakeSmtpTls.StartTls)]
    [InlineData(MailSecurity.Tls, FakeSmtpTls.Implicit)]
    public async Task With_TLS_the_message_arrives(MailSecurity security, FakeSmtpTls tls)
    {
        using var certificate = Certificate(_host);
        using var smtp = new FakeSmtp(tls, certificate);

        var result = await SendAsync(Server(smtp, security, "tokama"));

        Assert.Equal((EmailOutcome.Sent, null), (result.Outcome, result.ErrorName));
        var message = Assert.Single(smtp.Messages);
        Assert.Equal(("Tokama", "from@example.test"), (message.From.Mailboxes.Single().Name, message.From.Mailboxes.Single().Address));
        Assert.Equal("to@example.test", Assert.Single(message.To.Mailboxes).Address);
        Assert.Equal("key-1.abc@example.test", message.MessageId);
        Assert.Equal("canary-subject", message.Subject);
        Assert.Equal("canary-text", message.TextBody!.Trim());
        // The machine's name is not told to the server.
        Assert.Equal("EHLO [127.0.0.1]", smtp.Commands[0]);
        var signIn = Assert.Single(smtp.Commands, c => c.StartsWith("AUTH PLAIN ", StringComparison.Ordinal));
        Assert.Equal("\0tokama\0" + _password, Encoding.UTF8.GetString(Convert.FromBase64String(signIn.Split(' ')[2])));
        NothingSecretIsLogged();
    }

    [Theory]
    [InlineData("wrong name", MailSecurity.Starttls)]
    [InlineData("expired", MailSecurity.Starttls)]
    [InlineData("self-signed", MailSecurity.Starttls)]
    [InlineData("self-signed", MailSecurity.Tls)]
    public async Task A_certificate_that_does_not_check_out_gets_no_password_and_no_message(string what, MailSecurity security)
    {
        using var certificate = what switch
        {
            "wrong name" => Certificate("other.example.test"),
            "expired" => Certificate(_host, expired: true),
            _ => Certificate(_host, selfSigned: true),
        };
        using var smtp = new FakeSmtp(security == MailSecurity.Tls ? FakeSmtpTls.Implicit : FakeSmtpTls.StartTls, certificate);

        var result = await SendAsync(Server(smtp, security, "tokama"));

        Assert.Equal((EmailOutcome.Failed, "certificate"), (result.Outcome, result.ErrorName));
        Assert.DoesNotContain(smtp.Commands, c => c.StartsWith("AUTH", StringComparison.Ordinal) || c.StartsWith("MAIL", StringComparison.Ordinal));
        NothingSecretIsLogged();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("tokama")]
    public async Task A_server_without_STARTTLS_gets_neither_password_nor_message(string? userName)
    {
        using var smtp = new FakeSmtp();

        var result = await SendAsync(Server(smtp, MailSecurity.Starttls, userName));

        Assert.Equal((EmailOutcome.Failed, "no_starttls"), (result.Outcome, result.ErrorName));
        Assert.All(smtp.Commands, c => Assert.True(c.StartsWith("EHLO", StringComparison.Ordinal) || c == "QUIT", c));
    }

    [Fact]
    public async Task Silence_on_the_port_for_TLS_from_the_start_says_that_STARTTLS_is_wrong_there()
    {
        using var smtp = new FakeSmtp();
        smtp.Respond = asked => asked == "CONNECT" ? "" : null;
        _test.Timeout = TimeSpan.FromSeconds(1);
        _test.ImplicitTlsPort = smtp.Port;

        var result = await SendAsync(Server(smtp, MailSecurity.Starttls));

        Assert.Equal((EmailOutcome.Failed, "no_starttls"), (result.Outcome, result.ErrorName));
    }

    [Fact]
    public async Task TLS_to_a_server_that_speaks_none_is_unreachable()
    {
        using var smtp = new FakeSmtp();

        var result = await SendAsync(Server(smtp, MailSecurity.Tls));

        Assert.Equal((EmailOutcome.Retry, "unreachable"), (result.Outcome, result.ErrorName));
        Assert.DoesNotContain(smtp.Commands, c => c.StartsWith("EHLO", StringComparison.Ordinal) || c.StartsWith("MAIL", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_server_that_offers_no_sign_in_gets_no_message_from_an_account_that_has_one()
    {
        using var smtp = new FakeSmtp { OffersAuth = false };

        var result = await SendAsync(Server(smtp, userName: "tokama"));

        Assert.Equal((EmailOutcome.Failed, "sign_in_refused"), (result.Outcome, result.ErrorName));
        Assert.Empty(smtp.Messages);
    }

    [Fact]
    public async Task Without_a_user_name_there_is_no_sign_in()
    {
        using var smtp = new FakeSmtp();

        Assert.Equal(EmailOutcome.Sent, (await SendAsync(Server(smtp))).Outcome);

        Assert.DoesNotContain(smtp.Commands, c => c.StartsWith("AUTH", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_book_that_breaks_off_on_the_way_is_tried_again()
    {
        using var smtp = new FakeSmtp { CutAfter = 1000 };
        var book = new EmailAttachment("book.epub", RandomNumberGenerator.GetBytes(5_000_000));

        var result = await SendAsync(Server(smtp), Message() with { Attachment = book });

        Assert.Equal((EmailOutcome.Retry, "unreachable"), (result.Outcome, result.ErrorName));
    }

    [Fact]
    public async Task A_book_arrives_whole_and_an_unanswered_one_is_not_sent_again()
    {
        using var smtp = new FakeSmtp();
        var content = RandomNumberGenerator.GetBytes(5_000_000);
        var message = Message() with { Attachment = new EmailAttachment("book.epub", content) };

        Assert.Equal(EmailOutcome.Sent, (await SendAsync(Server(smtp), message)).Outcome);
        smtp.Respond = asked => asked == "." ? FakeSmtp.Close : null;
        var broken = await SendAsync(Server(smtp), message);

        Assert.Equal((EmailOutcome.Failed, "unclear"), (broken.Outcome, broken.ErrorName));
        var file = Assert.IsType<MimePart>(Assert.Single(smtp.Messages[0].Attachments));
        using var received = new MemoryStream();
        await file.Content!.DecodeToAsync(received, Ct);
        Assert.Equal(("book.epub", true), (file.FileName, content.AsSpan().SequenceEqual(received.ToArray())));
    }

    [Theory]
    [InlineData(MailSecurity.None, "93.184.216.34", "address_not_allowed")]
    [InlineData(MailSecurity.Tls, "169.254.169.254", "address_not_allowed")]
    [InlineData(MailSecurity.Starttls, "::ffff:169.254.169.254", "address_not_allowed")]
    [InlineData(MailSecurity.Tls, null, "unreachable")]
    public async Task A_name_that_leads_nowhere_allowed_opens_no_connection(MailSecurity security, string? address, string error)
    {
        _resolved = address is null ? [] : [IPAddress.Parse(address)];

        var result = await SendAsync(new MailServer(_host, 25, security, null, null, "from@example.test", "abc"));

        Assert.Equal(error, result.ErrorName);
        Assert.Equal(error == "unreachable" ? EmailOutcome.Retry : EmailOutcome.Failed, result.Outcome);
        Assert.Empty(_connected);
    }

    [Fact]
    public async Task The_connection_goes_to_the_address_that_was_checked()
    {
        using var smtp = new FakeSmtp();
        _resolved = [IPAddress.Parse("93.184.216.34"), IPAddress.Loopback];

        Assert.Equal(EmailOutcome.Sent, (await SendAsync(Server(smtp))).Outcome);

        Assert.Equal(new IPEndPoint(IPAddress.Loopback, smtp.Port), Assert.Single(_connected));
    }

    [Fact]
    public async Task A_port_nobody_listens_on_is_unreachable()
    {
        using var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        var port = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();

        var result = await SendAsync(new MailServer(_host, port, MailSecurity.None, null, null, "from@example.test", "abc"));

        Assert.Equal((EmailOutcome.Retry, "unreachable"), (result.Outcome, result.ErrorName));
    }

    [Theory]
    [InlineData("from@example.test\r\nBcc: x@example.test", "to@example.test", "sender_refused")]
    [InlineData("from@example.test", "to@example.test\r\nBcc: x@example.test", "recipient_refused")]
    [InlineData("from@example.test", "to@example.test, x@example.test", "recipient_refused")]
    [InlineData("from@example.test", "<x@example.test>", "recipient_refused")]
    public async Task An_address_that_is_not_one_address_opens_no_connection(string from, string to, string error)
    {
        using var smtp = new FakeSmtp();

        var result = await SendAsync(Server(smtp) with { From = from }, Message() with { To = to });

        Assert.Equal((EmailOutcome.Failed, error), (result.Outcome, result.ErrorName));
        Assert.Equal(0, smtp.Connections);
    }

    [Fact]
    public async Task A_line_break_in_the_subject_or_a_file_name_adds_no_header()
    {
        using var smtp = new FakeSmtp();
        var message = Message() with
        {
            Subject = "A book\r\nBcc: x@example.test",
            Attachment = new EmailAttachment("a\r\nBcc: y@example.test .epub", new byte[] { 1 }),
        };

        Assert.Equal(EmailOutcome.Sent, (await SendAsync(Server(smtp), message)).Outcome);

        var sent = Assert.Single(smtp.Messages);
        Assert.Null(sent.Headers["Bcc"]);
        Assert.Equal("A book  Bcc: x@example.test", sent.Subject);
        Assert.Single(smtp.Commands, c => c.StartsWith("RCPT", StringComparison.Ordinal));
    }

    private static EmailMessage Message() => new("key-1", "to@example.test", "canary-subject", "canary-text", "<p>canary-html</p>", null);

    private static MailServer Server(FakeSmtp smtp, MailSecurity security = MailSecurity.None, string? userName = null) =>
        new(_host, smtp.Port, security, userName, userName is null ? null : _password, "from@example.test", "abc");

    private Task<EmailResult> SendAsync(MailServer server, EmailMessage? message = null)
    {
        // A send with no account needs neither the database nor the secrets.
        var sender = new SmtpEmailSender(
            null!, null!, new MailServerConnector(new FakeDnsResolver(_resolved), _test), _test, TimeProvider.System,
            _loggers.CreateLogger<SmtpEmailSender>());
        return sender.TestAsync(server, message ?? Message(), Ct);
    }

    private void NothingSecretIsLogged()
    {
        var signIn = Convert.ToBase64String(Encoding.UTF8.GetBytes("\0tokama\0" + _password));
        Assert.DoesNotContain(_logs.Lines, line =>
            line.Contains("canary", StringComparison.Ordinal) || line.Contains("@example.test", StringComparison.Ordinal)
            || line.Contains(signIn, StringComparison.Ordinal));
    }

    internal static X509Certificate2 Authority()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Tokama test authority", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        return request.CreateSelfSigned(_now.AddDays(-30), _now.AddDays(30));
    }

    internal static X509Certificate2 Certificate(string name, bool expired = false, bool selfSigned = false)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=" + name, key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(name);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        var (from, to) = (_now.AddDays(-20), expired ? _now.AddDays(-1) : _now.AddDays(20));
        using var made = selfSigned
            ? request.CreateSelfSigned(from, to)
            : request.Create(TestAuthority, from, to, RandomNumberGenerator.GetBytes(12)).CopyWithPrivateKey(key);
        // Through PKCS#12: not every platform's TLS server takes a key that only lives in memory.
        return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pkcs12), null);
    }
}
