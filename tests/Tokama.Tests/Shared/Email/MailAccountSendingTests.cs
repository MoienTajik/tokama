using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Email;
using Tokama.Shared.Secrets;
using Tokama.Tests.Fakes;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Email;

/// <summary>A send through the stored account, by the real host.</summary>
public sealed class MailAccountSendingTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EmailMessage Message => new("key-1", TestMail.To, "subject", "text", "<p>text</p>", null);

    [Fact]
    public async Task The_real_host_trusts_no_root_of_its_own_and_changes_no_limit()
    {
        using var host = TestHosts.BuildDigest(db.ConnectionString);
        await host.StartAsync(Ct);

        var options = host.Services.GetRequiredService<MailTestOptions>();

        Assert.Equal((0, null, 465, null), (options.Roots.Count, options.Timeout, options.ImplicitTlsPort, options.Connect));
        await host.StopAsync(Ct);
    }

    [Fact]
    public async Task The_stored_password_signs_in_and_the_result_is_noted_on_the_account()
    {
        using var smtp = new FakeSmtp();
        using var host = TestHosts.BuildDigest(db.ConnectionString);
        await ConnectAsync(host, smtp.Port);

        Assert.Equal(EmailOutcome.Sent, (await SendAsync(host)).Outcome);

        Assert.Contains("AUTH PLAIN " + Convert.ToBase64String("\0tokama\0stored-password"u8), smtp.Commands);
        var account = await AccountAsync();
        Assert.Equal((true, false, null), (account.LastSentAt is not null, account.LastFailedAt is not null, account.LastError));

        smtp.Respond = asked => asked == "AUTH" ? "535 5.7.8 no" : null;
        Assert.Equal("sign_in_refused", (await SendAsync(host)).ErrorName);

        account = await AccountAsync();
        Assert.Equal((true, "sign_in_refused"), (account.LastFailedAt is not null, account.LastError));
    }

    [Fact]
    public async Task A_late_result_does_not_mark_an_account_that_was_saved_meanwhile()
    {
        using var smtp = new FakeSmtp();
        using var host = TestHosts.BuildDigest(db.ConnectionString);
        await ConnectAsync(host, smtp.Port);
        smtp.Respond = asked =>
        {
            if (asked == ".")
            {
                using var context = db.NewContext();
                context.Database.ExecuteSql($"UPDATE mail_account SET updated_at = {DateTimeOffset.UnixEpoch}");
            }

            return null;
        };

        Assert.Equal(EmailOutcome.Sent, (await SendAsync(host)).Outcome);

        Assert.Null((await AccountAsync()).LastSentAt);
    }

    [Fact]
    public async Task A_password_that_cannot_be_decrypted_opens_no_connection()
    {
        using var smtp = new FakeSmtp();
        using var host = TestHosts.BuildDigest(db.ConnectionString);
        await ConnectAsync(host, smtp.Port);
        await using (var context = db.NewContext())
        {
            await context.MailAccounts.ExecuteUpdateAsync(set => set.SetProperty(a => a.Password, new byte[] { 1, 2, 3 }), Ct);
        }

        var result = await SendAsync(host);

        Assert.Equal((EmailOutcome.Failed, "password_unreadable"), (result.Outcome, result.ErrorName));
        Assert.Equal(0, smtp.Connections);
        Assert.Equal("password_unreadable", (await AccountAsync()).LastError);
    }

    [Fact]
    public async Task Without_an_account_nothing_is_sent()
    {
        using var host = TestHosts.BuildDigest(db.ConnectionString);
        await using (var context = db.NewContext())
        {
            await context.MailAccounts.ExecuteDeleteAsync(Ct);
        }

        var result = await SendAsync(host);

        Assert.Equal((EmailOutcome.Failed, "no_account"), (result.Outcome, result.ErrorName));
    }

    private static async Task<EmailResult> SendAsync(IHost host)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(Message, Ct);
    }

    private async Task ConnectAsync(IHost host, int port)
    {
        await TestMail.ConnectAsync(db, port);
        var password = host.Services.GetRequiredService<ISecretProtector>().Protect(SecretNames.MailPassword, "stored-password");
        await using var context = db.NewContext();
        await context.MailAccounts.ExecuteUpdateAsync(
            set => set.SetProperty(a => a.UserName, "tokama").SetProperty(a => a.Password, password), Ct);
    }

    private async Task<MailAccount> AccountAsync()
    {
        await using var context = db.NewContext();
        return await context.MailAccounts.AsNoTracking().SingleAsync(Ct);
    }
}
