using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data.Entities;

namespace Tokama.Tests.Infrastructure;

/// <summary>A connected mail account for the slice tests: a server on 127.0.0.1 without TLS or sign-in.</summary>
internal static class TestMail
{
    public const string From = "tokama@example.test";

    public const string To = "owner@example.test";

    public const string Tag = "0123456789abcdef";

    /// <summary>The <c>Message-ID</c> of the email with this key.</summary>
    public static string MessageId(string key) => $"{key}.{Tag}@example.test";

    /// <summary>Stores the account in place of any other, connected long before the tests' clocks.</summary>
    public static async Task ConnectAsync(TestDb db, int port = 25, string to = To)
    {
        await using var context = db.NewContext();
        await context.MailAccounts.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        context.MailAccounts.Add(Account(port, to));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public static MailAccount Account(int port = 25, string to = To)
    {
        var at = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        return new MailAccount
        {
            Kind = MailKind.Other,
            Host = "127.0.0.1",
            Port = port,
            Security = MailSecurity.None,
            FromAddress = From,
            ToAddress = to,
            SiteAddress = "https://tokama.example",
            MessageTag = Tag,
            ConnectedAt = at,
            UpdatedAt = at,
        };
    }
}
