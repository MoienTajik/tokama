using System.Net;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Tokama.Shared.Ai;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Email;
using Tokama.Shared.Secrets;
using Tokama.Shared.Versioning;
using Tokama.Tests.Fakes;
using Tokama.Tests.Features.ApiKeys;
using Tokama.Tests.Features.Digests;
using Tokama.Tests.Infrastructure;
using static Tokama.Tests.Features.Digests.DigestAnswers;
using static Tokama.Tests.Features.Digests.DigestHarness;

namespace Tokama.Tests.Shared.Data;

/// <summary>The app after a copy was put back: what it can still read, and what the next start does.</summary>
public sealed class AfterARestoreTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Root => TestDataFolder.For(db.ConnectionString);

    // A copy holds the AI key and the mail password encrypted; what opens them is in the keys folder.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_key_and_the_mail_password_work_with_the_same_keys_and_are_asked_for_again_without(bool sameKeys)
    {
        using var smtp = new FakeSmtp();
        var world = await DigestWorld.CreateAsync(db);
        await world.FourItemsAsync();
        await TestMail.ConnectAsync(db, smtp.Port);
        var password = TestSecrets.For(db.ConnectionString).Protect(SecretNames.MailPassword, "stored-password");
        await using (var context = db.NewContext())
        {
            await context.MailAccounts.ExecuteUpdateAsync(
                set => set.SetProperty(a => a.UserName, "tokama").SetProperty(a => a.Password, password), Ct);
        }

        var copies = new DatabaseCopies(Root);
        var name = copies.WriteNightly(new DateOnly(2027, 1, 20))!.Name;
        await using (var context = db.NewContext())
        {
            await context.ApiKeys.ExecuteDeleteAsync(Ct);
            await context.MailAccounts.ExecuteDeleteAsync(Ct);
        }

        // As on a new machine that only got the database.
        if (!sameKeys)
        {
            Directory.Delete(Path.Combine(Root, "keys"), recursive: true);
        }

        SqliteConnection.ClearAllPools(); // no Tokama runs while a copy is put back
        new DatabaseRestore(Root, copies, TimeProvider.System).Restore(name, () => Stream.Null);

        using var digest = DigestHarness.Create(db, sameKeys ? [Answer(Json(Pick("1")))] : []);
        await digest.RunAsync();
        using var host = TestHosts.BuildDigest(db.ConnectionString);
        await using var scope = host.Services.CreateAsyncScope();
        var sent = await scope.ServiceProvider.GetRequiredService<IEmailSender>()
            .SendAsync(new EmailMessage("after", TestMail.To, "subject", "text", "<p>text</p>", null), Ct);

        var ran = await world.DigestAsync();
        if (sameKeys)
        {
            Assert.Equal((DigestStatus.Ok, null), (ran.Status, ran.ErrorKind));
            Assert.Equal(EmailOutcome.Sent, sent.Outcome);
            Assert.Contains("AUTH PLAIN " + Convert.ToBase64String("\0tokama\0stored-password"u8), smtp.Commands);
            return;
        }

        Assert.Equal((DigestStatus.Failed, AiErrorKinds.KeyUnreadable), (ran.Status, ran.ErrorKind));
        Assert.Equal((EmailOutcome.Failed, "password_unreadable"), (sent.Outcome, sent.ErrorName));
        Assert.Equal(0, smtp.Connections);
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add(TestAuthHandler.HeaderName, "1");
        Assert.Contains("Save your key again", await PageAsync(client, ApiKeyWebHarness.Page), StringComparison.Ordinal);
        Assert.Contains("couldn’t read its saved mail password", await PageAsync(client, "/settings/notifications"), StringComparison.Ordinal);
        await PageAsync(client, "/today");
    }

    // The app's own database has one migration only, so the small one stands in: it has what the copy and the restore read.
    [Fact]
    public async Task A_copy_with_an_older_schema_is_updated_by_the_next_start_which_copies_it_first()
    {
        var root = Directory.CreateTempSubdirectory("tokama-older-").FullName;
        try
        {
            var time = new FakeTimeProvider(new DateTimeOffset(2027, 1, 20, 3, 4, 5, TimeSpan.Zero));
            var live = Path.Combine(root, "tokama.db");
            var backups = Path.Combine(root, "backups");
            Task<string?> StartAsync(Type? next, string version) => new DatabaseFile(
                root, c => SmallContext.Open(c, next), AppVersion.Parse(version)!, time, NullLogger<DatabaseFile>.Instance)
                .PrepareAsync(Ct);
            await StartAsync(null, "1.4.2");
            await ScalarAsync(live, "CREATE TABLE account (password_hash TEXT, session_stamp TEXT)");
            var older = await StartAsync(typeof(SmallContext.Good), "1.5.0");
            await ScalarAsync(live, "DELETE FROM feeds");
            SqliteConnection.ClearAllPools();
            time.Advance(TimeSpan.FromHours(1));

            new DatabaseRestore(root, new DatabaseCopies(root), time).Restore(older!, () => Stream.Null);

            const string good = "SELECT count(*) FROM sqlite_master WHERE name = 'good'";
            Assert.Equal(0L, await ScalarAsync(live, good));
            var again = await StartAsync(typeof(SmallContext.Good), "1.5.0");

            Assert.Equal("before-1.5.0-from-1.4.2-20270120-040405.db", again);
            Assert.Equal(1L, await ScalarAsync(live, good));
            Assert.Equal(1L, await ScalarAsync(live, "SELECT count(*) FROM feeds"));
            Assert.Equal(0L, await ScalarAsync(Path.Combine(backups, again!), good));
            Assert.Equal(1L, await ScalarAsync(Path.Combine(backups, again!), "SELECT count(*) FROM feeds"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<string> PageAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<object?> ScalarAsync(string path, string sql)
    {
        await using var connection = new SqliteConnection(DatabaseFile.ConnectionString(path, pooling: false));
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
#pragma warning disable CA2100 // The SQL of these tests is written here.
        command.CommandText = sql;
#pragma warning restore CA2100
        return await command.ExecuteScalarAsync(Ct);
    }
}
