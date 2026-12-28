using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MimeKit;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Secrets;

namespace Tokama.Shared.Email;

/// <summary>
/// SMTP with MailKit, one connection for each email. It never retries; the caller does. MailKit's and the server's words
/// can hold an address or the content, so only our error word and the exception's type are ever logged.
/// </summary>
internal sealed partial class SmtpEmailSender(
    IDbContextFactory<TokamaDbContext> contexts, ISecretProtector secrets, MailServerConnector connector,
    MailTestOptions test, TimeProvider time, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private const string _fromName = "Tokama";

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    // A book has up to 5 MB.
    private static readonly TimeSpan _attachmentTimeout = TimeSpan.FromSeconds(120);

    private enum Stage
    {
        Connecting,
        SigningIn,
        Sending,
    }

    public async Task<EmailResult> SendAsync(EmailMessage message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        MailAccount? account;
        await using (var db = await contexts.CreateDbContextAsync(ct))
        {
            account = await db.MailAccounts.AsNoTracking().SingleOrDefaultAsync(ct);
        }

        if (account is null)
        {
            return new EmailResult(EmailOutcome.Failed, EmailErrors.NoAccount);
        }

        EmailResult result;
        try
        {
            var password = account.Password is { } stored ? secrets.Unprotect(SecretNames.MailPassword, stored) : null;
            result = await DeliverAsync(
                new MailServer(
                    account.Host, account.Port, account.Security, account.UserName, password, account.FromAddress, account.MessageTag),
                message, ct);
        }
        catch (SecretUnreadableException)
        {
            LogNotSent(logger, LogLevel.Error, message.Key, EmailErrors.PasswordUnreadable, nameof(SecretUnreadableException));
            result = new EmailResult(EmailOutcome.Failed, EmailErrors.PasswordUnreadable);
        }

        await NoteAsync(account.UpdatedAt, result, message.Key);
        return result;
    }

    public Task<EmailResult> TestAsync(MailServer candidate, EmailMessage message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(message);
        return DeliverAsync(candidate, message, ct);
    }

    public async Task<EmailResult> TestWithStoredPasswordAsync(MailServer candidate, EmailMessage message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(message);
        MailAccount? account;
        await using (var db = await contexts.CreateDbContextAsync(ct))
        {
            account = await db.MailAccounts.AsNoTracking().SingleOrDefaultAsync(ct);
        }

        // The rule stands here, next to the only place that decrypts: a form cannot send the password somewhere else.
        if (account?.Password is not { } stored || account.Host != candidate.Host || account.Port != candidate.Port
            || account.Security != candidate.Security || account.UserName != candidate.UserName)
        {
            return new EmailResult(EmailOutcome.Failed, EmailErrors.PasswordNeeded);
        }

        try
        {
            return await DeliverAsync(candidate with { Password = secrets.Unprotect(SecretNames.MailPassword, stored) }, message, ct);
        }
        catch (SecretUnreadableException)
        {
            return Refuse(message.Key, EmailOutcome.Failed, EmailErrors.PasswordUnreadable, nameof(SecretUnreadableException));
        }
    }

    /// <summary>Only on the account that was used: a late failure of an old one must not mark a new one.</summary>
    private async Task NoteAsync(DateTimeOffset read, EmailResult result, string key)
    {
        try
        {
            var now = time.GetDbNow();
            await using var db = await contexts.CreateDbContextAsync(CancellationToken.None);
            var account = db.MailAccounts.Where(a => a.Id == MailAccount.OnlyId && a.UpdatedAt == read);
            if (result.Outcome == EmailOutcome.Sent)
            {
                await account.ExecuteUpdateAsync(
                    set => set.SetProperty(a => a.LastSentAt, now).SetProperty(a => a.LastError, (string?)null), CancellationToken.None);
            }
            else
            {
                await account.ExecuteUpdateAsync(
                    set => set.SetProperty(a => a.LastFailedAt, now).SetProperty(a => a.LastError, result.ErrorName), CancellationToken.None);
            }
        }
#pragma warning disable CA1031 // The email may be out: a failed note must not make the caller send it again.
        catch (Exception e)
#pragma warning restore CA1031
        {
            LogNotNoted(logger, key, e.GetType().Name);
        }
    }

    private async Task<EmailResult> DeliverAsync(MailServer server, EmailMessage message, CancellationToken ct)
    {
        if (!MailAddressRules.IsValid(server.From))
        {
            return Refuse(message.Key, EmailOutcome.Failed, EmailErrors.SenderRefused, "");
        }

        if (!MailAddressRules.IsValid(message.To))
        {
            return Refuse(message.Key, EmailOutcome.Failed, EmailErrors.RecipientRefused, "");
        }

        var limit = test.Timeout ?? (message.Attachment is null ? _timeout : _attachmentTimeout);
        using var clock = new CancellationTokenSource(limit);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(ct, clock.Token);
        var stage = Stage.Connecting;
        var written = new Written();
        var certificateRefused = false;
        try
        {
            using var mime = Build(server, message);
            using var client = new SmtpClient
            {
                // Otherwise the server is greeted with this machine's name.
                LocalDomain = "127.0.0.1",
                // It would call addresses named in the certificate, and fail when they don't answer.
                CheckCertificateRevocation = false,
                // Later than our clock: two that end at once would make "the time is over" a matter of luck.
                Timeout = (int)(limit + TimeSpan.FromSeconds(10)).TotalMilliseconds,
            };
            client.ServerCertificateValidationCallback = (_, certificate, _, errors) =>
            {
                var trusted = IsTrusted(certificate, errors);
                certificateRefused = !trusted;
                return trusted;
            };

            var socket = await connector.ConnectAsync(server.Host, server.Port, server.Security, both.Token);
            try
            {
                // Never an option that goes on without TLS when the server offers none.
                var security = server.Security switch
                {
                    MailSecurity.Starttls => SecureSocketOptions.StartTls,
                    MailSecurity.Tls => SecureSocketOptions.SslOnConnect,
                    _ => SecureSocketOptions.None,
                };
                await client.ConnectAsync(socket, server.Host, server.Port, security, both.Token);
            }
            catch
            {
                socket.Dispose();
                throw;
            }

            if (server.UserName is not null)
            {
                stage = Stage.SigningIn;
                await client.AuthenticateAsync(server.UserName, server.Password ?? "", both.Token);
            }

            stage = Stage.Sending;
            await client.SendAsync(mime, both.Token, written);

            try
            {
                await client.DisconnectAsync(true, both.Token);
            }
#pragma warning disable CA1031 // The server has taken the message; how the goodbye goes changes nothing.
            catch (Exception)
#pragma warning restore CA1031
            {
            }

            return new EmailResult(EmailOutcome.Sent, null);
        }
#pragma warning disable CA1031 // Every failure is a result: an exception that left here would be logged with its words.
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested || written.All)
#pragma warning restore CA1031
        {
            var (outcome, error) = Classify(e, stage, server, written.All, certificateRefused, clock.IsCancellationRequested);
            return Refuse(message.Key, outcome, error, e.GetType().Name);
        }
    }

    private (EmailOutcome, string) Classify(
        Exception e, Stage stage, MailServer server, bool allWritten, bool certificateRefused, bool timeIsOver)
    {
        // An answer, also after the whole message, is a refusal. Only a missing answer leaves it open. A refused sign-in
        // holds the server's answer inside: a 4xx one is tried again.
        if ((e as SmtpCommandException ?? e.InnerException as SmtpCommandException) is { } command)
        {
            var status = (int)command.StatusCode;
            var error = stage == Stage.SigningIn || status == 530
                ? EmailErrors.SignInRefused
                // "Too big" also answers MAIL FROM, and says nothing against the sender.
                : status == 552 ? EmailErrors.Refused
                : command.ErrorCode switch
                {
                    SmtpErrorCode.SenderNotAccepted => EmailErrors.SenderRefused,
                    SmtpErrorCode.RecipientNotAccepted => EmailErrors.RecipientRefused,
                    _ => EmailErrors.Refused,
                };
            return (status >= 500 ? EmailOutcome.Failed : EmailOutcome.Retry, error);
        }

        if (allWritten)
        {
            return (EmailOutcome.Failed, EmailErrors.Unclear);
        }

        if (e is MailConnectException connect)
        {
            return (connect.Error == EmailErrors.AddressNotAllowed ? EmailOutcome.Failed : EmailOutcome.Retry, connect.Error);
        }

        if (certificateRefused)
        {
            return (EmailOutcome.Failed, EmailErrors.Certificate);
        }

        if (timeIsOver)
        {
            // A server that expects TLS from the start waits for it and says nothing.
            return stage == Stage.Connecting && server.Security == MailSecurity.Starttls && server.Port == test.ImplicitTlsPort
                ? (EmailOutcome.Failed, EmailErrors.NoStartTls)
                : (EmailOutcome.Retry, EmailErrors.Timeout);
        }

        return e switch
        {
            NotSupportedException when stage == Stage.Connecting => (EmailOutcome.Failed, EmailErrors.NoStartTls),
            NotSupportedException when stage == Stage.SigningIn => (EmailOutcome.Failed, EmailErrors.SignInRefused),
            MailKit.Security.AuthenticationException or ServiceNotAuthenticatedException => (EmailOutcome.Failed, EmailErrors.SignInRefused),
            TimeoutException => (EmailOutcome.Retry, EmailErrors.Timeout),
            IOException or SslHandshakeException or SmtpProtocolException or ServiceNotConnectedException
                or System.Net.Sockets.SocketException => (EmailOutcome.Retry, EmailErrors.Unreachable),
            _ => (EmailOutcome.Retry, EmailErrors.Internal),
        };
    }

    private EmailResult Refuse(string key, EmailOutcome outcome, string error, string exception)
    {
        LogNotSent(logger, outcome == EmailOutcome.Retry ? LogLevel.Warning : LogLevel.Error, key, error, exception);
        return new EmailResult(outcome, error);
    }

    private bool IsTrusted(X509Certificate? certificate, SslPolicyErrors errors)
    {
        if (errors == SslPolicyErrors.None)
        {
            return true;
        }

        // Only a test has roots of its own, and they replace nothing but the chain.
        if (errors != SslPolicyErrors.RemoteCertificateChainErrors || test.Roots.Count == 0 || certificate is not X509Certificate2 own)
        {
            return false;
        }

        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.AddRange(test.Roots);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return chain.Build(own);
    }

    private MimeMessage Build(MailServer server, EmailMessage message)
    {
        var body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody };
        if (message.Attachment is { } file)
        {
            body.Attachments.Add(OneLine(file.FileName), file.Content.ToArray());
        }

        var mime = new MimeMessage
        {
            Subject = OneLine(message.Subject),
            Date = time.GetUtcNow(),
            MessageId = $"{message.Key}.{server.MessageTag}@{server.From[(server.From.IndexOf('@', StringComparison.Ordinal) + 1)..]}",
            Body = body.ToMessageBody(),
        };
        mime.From.Add(new MailboxAddress(_fromName, server.From));
        mime.To.Add(new MailboxAddress("", message.To));
        return mime;
    }

    private static string OneLine(string text) => string.Concat(text.Select(c => char.IsControl(c) ? ' ' : c));

    [LoggerMessage(Message = "Email {Key} not sent: {ErrorName} ({Exception})")]
    private static partial void LogNotSent(ILogger logger, LogLevel level, string key, string errorName, string exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Email {Key}: the result was not noted on the mail account ({Exception})")]
    private static partial void LogNotNoted(ILogger logger, string key, string exception);

    /// <summary>Whether all of the message went out.</summary>
    private sealed class Written : ITransferProgress
    {
        private long _total;
        private long _done;

        public bool All => _total > 0 && _done >= _total;

        public void Report(long bytesTransferred, long totalSize) => (_done, _total) = (bytesTransferred, totalSize);

        public void Report(long bytesTransferred) => _done = bytesTransferred;
    }
}
