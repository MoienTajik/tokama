namespace Tokama.Shared.Email;

/// <summary>
/// Sends one email over one connection to the owner's mail server. Every failure comes back as a result; only
/// <see cref="OperationCanceledException"/> is thrown, when <c>ct</c> is cancelled before all of the message was written.
/// </summary>
public interface IEmailSender
{
    /// <summary>With the stored account, and notes on it how the send went.</summary>
    Task<EmailResult> SendAsync(EmailMessage message, CancellationToken ct);

    /// <summary>With an account that isn't stored. It writes nothing.</summary>
    Task<EmailResult> TestAsync(MailServer candidate, EmailMessage message, CancellationToken ct);

    /// <summary>
    /// <see cref="TestAsync"/> with the stored password, for a change that keeps it. Only the server it is stored for gets
    /// it: a candidate whose host, port, security or user name differ ends as <see cref="EmailErrors.PasswordNeeded"/>.
    /// </summary>
    Task<EmailResult> TestWithStoredPasswordAsync(MailServer candidate, EmailMessage message, CancellationToken ct);
}

/// <summary>
/// One email to one address, from the account's own. <paramref name="Key"/> names the email: a retry passes the same one,
/// so that it has the same <c>Message-ID</c>.
/// </summary>
public sealed record EmailMessage(
    string Key, string To, string Subject, string TextBody, string HtmlBody, EmailAttachment? Attachment = null);

/// <summary>One file. The caller chooses a fixed name and keeps the file small.</summary>
public sealed record EmailAttachment(string FileName, ReadOnlyMemory<byte> Content);

/// <summary>What it takes to reach a mail server and to write from it. Its text form says nothing of it.</summary>
public sealed record MailServer(
    string Host, int Port, Data.Entities.MailSecurity Security, string? UserName, string? Password, string From, string MessageTag)
{
    public override string ToString() => nameof(MailServer);
}

public enum EmailOutcome
{
    Sent,
    Retry,
    Failed,
}

/// <param name="Outcome">What the caller does next.</param>
/// <param name="ErrorName">A constant of <see cref="EmailErrors"/>, never a server's words. Null when sent.</param>
public sealed record EmailResult(EmailOutcome Outcome, string? ErrorName);
