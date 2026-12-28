using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Email;
using Tokama.Shared.SafeHttp;
using Tokama.Tests.Fakes;
using Tokama.Tests.Features.DigestPage;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Shared.Email;
using Tokama.Tests.Shared.SafeHttp;

namespace Tokama.Tests.Features.Notifications;

/// <summary>The mail account on <c>/settings/notifications</c>, against a mail server on loopback.</summary>
public sealed partial class MailAccountPagesTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _settings = "/settings/notifications";
    private const string _password = "canary-mail-password";
    private const string _address = "ada@example.test";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("icloud", "smtp.mail.me.com")]
    [InlineData("gmail", "smtp.gmail.com")]
    [InlineData("other", "127.0.0.1")]
    public async Task A_test_email_that_goes_out_saves_the_account_with_an_encrypted_password(string kind, string host)
    {
        var other = kind == "other";
        using var certificate = SmtpEmailSenderTests.Certificate(host);
        using var smtp = new FakeSmtp(other ? FakeSmtpTls.Plain : FakeSmtpTls.StartTls, other ? null : certificate);
        await using var factory = Factory(smtp);
        await ResetAsync();
        using var client = SignedIn(factory);

        // What a preset gets posted for server, port and security is ignored.
        using var posted = await PostAsync(client, "Connect", other
            ? Other(smtp.Port, origin: "http://tokama.local:8080")
            : [("kind", kind), ("address", _address), ("password", "canary mail password"), ("host", "evil.example.test"),
                ("port", "25"), ("security", "none"), ("origin", "http://tokama.local:8080")]);

        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
        var account = (await AccountAsync())!;
        Assert.Equal(
            (host, other ? smtp.Port : 587, other ? MailSecurity.None : MailSecurity.Starttls, _address, "http://tokama.local:8080"),
            (account.Host, account.Port, account.Security, account.ToAddress, account.SiteAddress));
        var password = kind == "gmail" ? "canarymailpassword" : other ? _password : "canary mail password";
        Assert.DoesNotContain(password, Encoding.UTF8.GetString(account.Password!), StringComparison.Ordinal);
        Assert.Contains("AUTH PLAIN " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"\0{_address}\0{password}")), smtp.Commands);
        var message = Assert.Single(smtp.Messages);
        Assert.Equal("A test from Tokama", message.Subject);
        Assert.Contains("http://tokama.local:8080", message.TextBody, StringComparison.Ordinal);
        Assert.True((await SettingAsync())!.DigestReady);

        var page = await client.GetStringAsync(_settings, Ct);
        Assert.Contains("Sent. Look for", page, StringComparison.Ordinal);
        Assert.Contains("Working", page, StringComparison.Ordinal);
        Assert.DoesNotContain("canary", page, StringComparison.Ordinal);
        var form = await client.GetStringAsync($"{_settings}?change=1", Ct);
        Assert.DoesNotContain("canary", form, StringComparison.Ordinal);
        Assert.Contains("Leave it empty to keep the one that is saved.", form, StringComparison.Ordinal);
        var another = await client.GetStringAsync($"{_settings}?with={(kind == "gmail" ? "icloud" : "gmail")}", Ct);
        Assert.DoesNotContain("Leave it empty", another, StringComparison.Ordinal);
        Assert.DoesNotContain(factory.Logs.Lines, line => line.Contains("canary", StringComparison.Ordinal));
    }

    // A new account from a browser without the script, which leaves the address for links empty.
    [Theory]
    [InlineData(null, "http://nas.local:8080")]
    [InlineData("https", "https://nas.local:8080")]
    [InlineData("javascript:alert(1)//", "http://nas.local:8080")]
    public async Task Without_the_script_the_links_get_the_address_the_browser_uses(string? forwarded, string address)
    {
        using var smtp = new FakeSmtp(FakeSmtpTls.Plain);
        await using var factory = Factory(smtp);
        await ResetAsync();
        // The cookie by hand: behind a proxy it is Secure, and this client would not send it back over http.
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false,
            BaseAddress = new Uri("http://nas.local:8080"),
        });
        client.DefaultRequestHeaders.Add(TestAuthHandler.HeaderName, "1");
        if (forwarded is not null)
        {
            client.DefaultRequestHeaders.Add("X-Forwarded-Proto", forwarded);
        }

        using var page = await client.GetAsync(_settings, Ct);
        client.DefaultRequestHeaders.Add("Cookie", page.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
        var token = AntiforgeryRegex().Match(await page.Content.ReadAsStringAsync(Ct)).Groups[1].Value;
        using var content = new FormUrlEncodedContent(Other(smtp.Port, origin: "")
            .Append(("__RequestVerificationToken", token)).Select(f => KeyValuePair.Create(f.Item1, f.Item2)));
        using var posted = await client.PostAsync($"{_settings}?handler=Connect", content, Ct);

        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
        Assert.Equal(address, (await AccountAsync())!.SiteAddress);
        Assert.Contains(address, Assert.Single(smtp.Messages).TextBody, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("AUTH", "535 5.7.8 canary-words", "The mail server refused the sign-in. Check the user name and the password.")]
    [InlineData("MAIL", "550 5.7.1 canary-words", "The mail server refused the address ada@example.test as the sender.")]
    [InlineData("RCPT", "550 5.1.1 canary-words", "The mail server refused to send to ada@example.test.")]
    [InlineData("DATA", "554 5.7.1 canary-words", "The mail server refused the email.")]
    public async Task A_test_email_that_fails_says_why_and_saves_nothing(string at, string reply, string sentence)
    {
        using var smtp = new FakeSmtp { Respond = asked => asked == at ? reply : null };
        await using var factory = Factory(smtp);
        await ResetAsync();
        using var client = SignedIn(factory);

        using var posted = await PostAsync(client, "Connect", Other(smtp.Port));

        var page = await TextAsync(posted);
        Assert.Contains("The test email wasn’t sent", page, StringComparison.Ordinal);
        Assert.Contains(sentence + " Nothing was saved.", page, StringComparison.Ordinal);
        Assert.Contains($"value=\"{_address}\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("canary", page, StringComparison.Ordinal);
        Assert.Null(await AccountAsync());
        Assert.Null(await SettingAsync());
    }

    [Theory]
    [InlineData("kind=icloud&address=nobody&password=x", "Enter an email address, such as name@example.com.")]
    [InlineData("kind=icloud&address=ada@example.test", "Enter the app password.")]
    [InlineData("kind=other&host=not a host&port=25&from=a@example.test&to=a@example.test", "Enter the mail server’s name")]
    [InlineData("kind=other&host=127.0.0.1&port=70000&from=a@example.test&to=a@example.test", "Enter the port as a number.")]
    [InlineData("kind=other&host=127.0.0.1&port=25&from=a@example.test&to=a@example.test&user=ada", "Enter the password too")]
    [InlineData("kind=other&host=127.0.0.1&port=25&from=a@example.test&to=a@example.test&password=x", "Enter the user name too")]
    public async Task A_wrong_field_opens_no_connection(string fields, string sentence)
    {
        using var smtp = new FakeSmtp();
        await using var factory = Factory(smtp);
        await ResetAsync();
        using var client = SignedIn(factory);

        using var posted = await PostAsync(client, "Connect", [.. fields.Split('&').Select(f => (f.Split('=')[0], f.Split('=')[1]))]);

        Assert.Contains(sentence, await TextAsync(posted), StringComparison.Ordinal);
        Assert.Equal(0, smtp.Connections);
        Assert.Null(await AccountAsync());
    }

    [Theory]
    [InlineData("host", "127.0.0.2")]
    [InlineData("port", "2525")]
    [InlineData("security", "starttls")]
    [InlineData("user", "eve@example.test")]
    public async Task The_saved_password_is_not_kept_for_another_server_or_user(string field, string value)
    {
        using var smtp = new FakeSmtp();
        await using var factory = Factory(smtp);
        await ResetAsync();
        using var client = SignedIn(factory);
        await ConnectAsync(client, smtp.Port);
        var before = (await AccountAsync())!;
        var connections = smtp.Connections;

        using var posted = await PostAsync(client, "Connect",
            [.. Other(smtp.Port, password: "").Select(f => f.Name == field ? (f.Name, value) : f)]);

        Assert.Contains(
            "Type the password again, because the server settings or the user name changed.", await TextAsync(posted), StringComparison.Ordinal);
        Assert.Equal(connections, smtp.Connections);
        var page = await TextAsync(posted);
        Assert.DoesNotContain("Leave it empty", page, StringComparison.Ordinal);
        Assert.Matches("id=\"password\"[^>]*autofocus", page);
        var after = (await AccountAsync())!;
        Assert.Equal((before.Host, before.Port), (after.Host, after.Port));
        Assert.Equal(before.Password, after.Password);
    }

    [Theory]
    [InlineData("icloud", "bea@example.test", "Type the app password again, because the address changed.")]
    [InlineData("gmail", "ada@example.test", "Enter the app password.")]
    [InlineData("other", "ada@example.test", "Enter the password too, or leave both empty.")]
    public async Task A_missing_password_is_asked_for_in_the_forms_own_words(string kind, string address, string sentence)
    {
        using var smtp = new FakeSmtp();
        await using var factory = Factory(smtp);
        await ResetAsync();
        using var client = SignedIn(factory);
        await using (var context = db.NewContext())
        {
            var account = TestMail.Account(587);
            account.Kind = MailKind.Icloud;
            account.Host = "smtp.mail.me.com";
            account.Security = MailSecurity.Starttls;
            account.UserName = account.FromAddress = _address;
            account.Password = [1];
            context.MailAccounts.Add(account);
            await context.SaveChangesAsync(Ct);
        }

        using var response = await PostAsync(client, "Connect", kind == "other"
            ? Other(smtp.Port, password: "")
            : [("kind", kind), ("address", address), ("password", ""), ("origin", "https://localhost")]);

        var page = await TextAsync(response);
        Assert.Contains(sentence, page, StringComparison.Ordinal);
        Assert.DoesNotContain("Leave it empty", page, StringComparison.Ordinal);
        Assert.Equal(0, smtp.Connections);
    }

    [Fact]
    public async Task After_a_failed_change_of_the_port_an_empty_password_is_not_said_to_keep_the_saved_one()
    {
        using var smtp = new FakeSmtp();
        await using var factory = Factory(smtp);
        await ResetAsync();
        using var client = SignedIn(factory);
        await ConnectAsync(client, smtp.Port);
        smtp.Respond = asked => asked == "AUTH" ? "535 5.7.8 no" : null;

        using var posted = await PostAsync(client, "Connect", Other(smtp.Port == 2525 ? 2526 : 2525, password: "wrong"));

        var page = await TextAsync(posted);
        Assert.Contains("The test email wasn’t sent", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Leave it empty", page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_save_that_another_one_overtakes_writes_nothing_and_shows_the_account(bool change)
    {
        using var smtp = new FakeSmtp();
        var meanwhile = new SaveMeanwhile(db);
        await using var factory = Factory(smtp, meanwhile);
        await ResetAsync();
        using var client = SignedIn(factory);
        if (change)
        {
            await ConnectAsync(client, smtp.Port);
        }

        meanwhile.Armed = true;
        using var posted = await PostAsync(client, "Connect", Other(smtp.Port, to: "late@example.test"));

        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
        Assert.False(meanwhile.Armed);
        Assert.NotEqual("late@example.test", (await AccountAsync())!.ToAddress);
    }

    /// <summary>Another save of the account, between the read and the write of the one under test.</summary>
    private sealed class SaveMeanwhile(TestDb db) : SaveChangesInterceptor
    {
        public bool Armed { get; set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Armed && eventData.Context!.ChangeTracker.Entries<MailAccount>().Any())
            {
                Armed = false;
                await using var context = db.NewContext();
                if (await context.MailAccounts.SingleOrDefaultAsync(cancellationToken) is { } other)
                {
                    other.UpdatedAt = other.UpdatedAt.AddSeconds(1);
                }
                else
                {
                    context.MailAccounts.Add(TestMail.Account());
                }

                await context.SaveChangesAsync(cancellationToken);
            }

            return result;
        }
    }

    [Fact]
    public async Task A_change_with_an_empty_password_keeps_it_the_choice_and_the_first_connection()
    {
        using var smtp = new FakeSmtp();
        await using var factory = Factory(smtp);
        await ResetAsync();
        using var client = SignedIn(factory);
        await ConnectAsync(client, smtp.Port);
        var before = (await AccountAsync())!;
        using var off = await PostAsync(client, null);
        factory.Clock.Advance(TimeSpan.FromDays(1));

        using var changed = await PostAsync(client, "Connect", Other(smtp.Port, password: "", to: "bea@example.test"));

        Assert.Equal(HttpStatusCode.Redirect, changed.StatusCode);
        var after = (await AccountAsync())!;
        Assert.Equal(("bea@example.test", before.ConnectedAt, before.MessageTag), (after.ToAddress, after.ConnectedAt, after.MessageTag));
        Assert.Equal(before.Password, after.Password);
        Assert.Equal(2, smtp.Commands.Count(c => c.StartsWith("AUTH PLAIN ", StringComparison.Ordinal)));
        Assert.False((await SettingAsync())!.DigestReady);
    }

    [Theory]
    [InlineData("ftp://tokama.local")]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://tokama.example.test/today")]
    [InlineData("http://ada@tokama.example.test")]
    [InlineData("")]
    public async Task The_address_for_links_is_an_http_or_https_origin(string origin)
    {
        using var smtp = new FakeSmtp();
        await using var factory = Factory(smtp);
        await ResetAsync();
        using var client = SignedIn(factory);
        await ConnectAsync(client, smtp.Port);

        using var posted = await PostAsync(client, "Connect", Other(smtp.Port, origin: origin));

        Assert.Contains("Enter the address you open Tokama with", await TextAsync(posted), StringComparison.Ordinal);
        Assert.Equal("https://localhost", (await AccountAsync())!.SiteAddress);
    }

    [Fact]
    public async Task Without_the_script_the_address_is_the_one_of_the_request_and_the_card_says_when_it_is_local()
    {
        using var smtp = new FakeSmtp();
        await using var factory = Factory(smtp);
        await ResetAsync();
        using var client = SignedIn(factory);

        await ConnectAsync(client, smtp.Port);

        Assert.Equal("https://localhost", (await AccountAsync())!.SiteAddress);
        Assert.Contains("works only on the machine that runs Tokama.", await client.GetStringAsync(_settings, Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failing_account_shows_on_the_page_and_on_Today_until_an_email_goes_out()
    {
        const string line = "Tokama couldn’t send your last email.";
        using var smtp = new FakeSmtp();
        await using var factory = Factory(smtp);
        var reader = await DigestPageSeed.CreateAsync(db);
        await ResetAsync();
        await reader.ReadyAsync();
        await reader.DigestAsync();
        using var client = SignedIn(factory);
        await ConnectAsync(client, smtp.Port);
        Assert.DoesNotContain(line, await TodayAsync(client), StringComparison.Ordinal);

        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        smtp.Respond = asked => asked == "AUTH" ? "535 5.7.8 canary-words" : null;
        using var failed = await PostAsync(client, "Test");

        var shown = await TextAsync(failed);
        Assert.Contains("The test email wasn’t sent", shown, StringComparison.Ordinal);
        Assert.Contains("Not sending", shown, StringComparison.Ordinal);
        var page = await client.GetStringAsync(_settings, Ct);
        Assert.Contains("The last email couldn’t be sent", WebUtility.HtmlDecode(page), StringComparison.Ordinal);
        Assert.Contains(
            "the mail server refused the sign-in. Press Change and enter the password again. Everything is in the app as always. Tokama tries again with the next email.",
            WebUtility.HtmlDecode(page), StringComparison.Ordinal);
        Assert.Contains(line, await TodayAsync(client), StringComparison.Ordinal);

        await using (var off = factory.WithWebHostBuilder(b => b.UseSetting("Notifications:Enabled", "false")))
        {
            using var without = off.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
            without.DefaultRequestHeaders.Add(TestAuthHandler.HeaderName, "1");
            Assert.DoesNotContain(line, await TodayAsync(without), StringComparison.Ordinal);
        }

        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        smtp.Respond = null;
        // The switch on the page a failed test leaves, sent where that page's own form says.
        var connections = smtp.Connections;
        var form = SwitchFormRegex().Match(shown);
        var target = form.Groups[1].Success ? form.Groups[1].Value : $"{_settings}?handler=Test";
        using (var off = new FormUrlEncodedContent([KeyValuePair.Create("__RequestVerificationToken", AntiforgeryRegex().Match(shown).Groups[1].Value)]))
        using (var saved = await client.PostAsync(target, off, Ct))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        Assert.Equal(connections, smtp.Connections);
        Assert.False((await SettingAsync())!.DigestReady);

        using var sent = await PostAsync(client, "Test");

        Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
        Assert.DoesNotContain(line, await TodayAsync(client), StringComparison.Ordinal);
        Assert.Contains("Working", await client.GetStringAsync(_settings, Ct), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Disconnect_removes_the_account_and_the_emails_that_waited(bool kindle)
    {
        using var smtp = new FakeSmtp();
        await using var factory = Factory(smtp);
        var reader = await DigestPageSeed.CreateAsync(db);
        await ResetAsync();
        var digestId = await reader.DigestAsync();
        using var client = SignedIn(factory);
        await ConnectAsync(client, smtp.Port);
        await using (var context = db.NewContext())
        {
            if (kindle)
            {
                context.BookSettings.Add(new BookSettings
                {
                    Enabled = true,
                    DayOfWeek = 7,
                    LocalTime = new TimeOnly(7, 0),
                    Minimum = 5,
                    NextAt = DateTimeOffset.UnixEpoch,
                    KindleAddress = "ada_47@kindle.com",
                });
            }

            context.Notifications.Add(new Notification
            {
                Kind = NotificationKind.DigestReady,
                DigestId = digestId,
                Status = NotificationStatus.Pending,
                NextAttemptAt = factory.Clock.GetUtcNow(),
                CreatedAt = factory.Clock.GetUtcNow(),
            });
            await context.SaveChangesAsync(Ct);
            var book = new Book
            {
                Status = BookStatus.Ready,
                Title = "A book",
                DueAt = factory.Clock.GetUtcNow(),
                BookDate = new DateOnly(2026, 12, 20),
                CreatedAt = factory.Clock.GetUtcNow(),
            };
            context.Books.Add(book);
            await context.SaveChangesAsync(Ct);
            context.BookSends.Add(new BookSend
            {
                BookId = book.Id,
                Kind = BookSendKind.Book,
                Status = BookSendStatus.Pending,
                ToAddress = "ada_47@kindle.com",
                NextAttemptAt = factory.Clock.GetUtcNow().AddHours(1),
                CreatedAt = factory.Clock.GetUtcNow(),
            });
            await context.SaveChangesAsync(Ct);
        }

        using var posted = await PostAsync(client, "Disconnect");

        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
        Assert.Null(await AccountAsync());
        await using (var context = db.NewContext())
        {
            Assert.Equal(NotificationStatus.Cancelled, (await context.Notifications.SingleAsync(Ct)).Status);
            var send = await context.BookSends.SingleAsync(Ct);
            Assert.Equal((BookSendStatus.Failed, "stopped", null), (send.Status, send.LastError, send.ToAddress));
        }

        var page = WebUtility.HtmlDecode(await client.GetStringAsync(_settings, Ct));
        Assert.Contains("Disconnected. Tokama removed the mail password and sends no email.", page, StringComparison.Ordinal);
        Assert.Equal(kindle, page.Contains("Your books no longer go to your Kindle either.", StringComparison.Ordinal));
        Assert.Contains("Choose a mail account first.", page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Connect")]
    [InlineData("Test")]
    [InlineData("Disconnect")]
    public async Task A_post_without_antiforgery_and_a_get_change_nothing(string handler)
    {
        using var smtp = new FakeSmtp();
        await using var factory = Factory(smtp);
        await ResetAsync();
        using var client = SignedIn(factory);
        await ConnectAsync(client, smtp.Port);
        var before = (await AccountAsync())!;
        var connections = smtp.Connections;

        using var fields = new FormUrlEncodedContent(
            Other(smtp.Port, to: "eve@example.test").Select(f => KeyValuePair.Create(f.Name, f.Value)));
        using var posted = await client.PostAsync($"{_settings}?handler={handler}", fields, Ct);
        using var got = await client.GetAsync($"{_settings}?handler={handler}&{await fields.ReadAsStringAsync(Ct)}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, posted.StatusCode);
        Assert.Equal(connections, smtp.Connections);
        var after = (await AccountAsync())!;
        Assert.Equal((before.ToAddress, before.UpdatedAt), (after.ToAddress, after.UpdatedAt));
    }

    private TokamaWebFactory Factory(FakeSmtp smtp, SaveMeanwhile? meanwhile = null)
    {
        // The preset servers' names resolve to loopback, and every connection lands on the fake server.
        var options = new MailTestOptions { Timeout = TimeSpan.FromSeconds(10) };
        options.Roots.Add(SmtpEmailSenderTests.TestAuthority);
        options.Connect = (socket, _, ct) => socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, smtp.Port), ct);
        return new TokamaWebFactory(db.ConnectionString, testServices: services =>
        {
            services.AddSingleton(options);
            if (meanwhile is not null)
            {
                services.ConfigureDbContext<TokamaDbContext>(o => o.AddInterceptors(meanwhile));
            }

            services.AddSingleton<IDnsResolver>(new FakeDnsResolver([IPAddress.Loopback]));
        });
    }

    private static (string Name, string Value)[] Other(
        int port, string password = _password, string to = _address, string? origin = null) =>
    [
        ("kind", "other"), ("host", "127.0.0.1"), ("port", port.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        ("security", "none"), ("user", _address), ("password", password), ("from", _address), ("to", to),
        // Null is a new form without the script; a change always has the field.
        ("origin", origin ?? "https://localhost"),
    ];

    private static async Task ConnectAsync(HttpClient client, int port)
    {
        using var posted = await PostAsync(client, "Connect", [.. Other(port).Where(f => f.Name != "origin"), ("origin", "")]);
        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
    }

    private static HttpClient SignedIn(TokamaWebFactory factory)
    {
        var client = factory.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add(TestAuthHandler.HeaderName, "1");
        return client;
    }

    private static async Task<HttpResponseMessage> PostAsync(
        HttpClient client, string? handler, params (string Name, string Value)[] fields)
    {
        var token = AntiforgeryRegex().Match(await client.GetStringAsync(_settings, Ct)).Groups[1].Value;
        Assert.NotEmpty(token);
        using var content = new FormUrlEncodedContent(
            fields.Append(("__RequestVerificationToken", token)).Select(f => KeyValuePair.Create(f.Item1, f.Item2)));
        return await client.PostAsync(handler is null ? _settings : $"{_settings}?handler={handler}", content, Ct);
    }

    private static async Task<string> TextAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<string> TodayAsync(HttpClient client) =>
        WebUtility.HtmlDecode(await client.GetStringAsync("/today", Ct));

    private async Task ResetAsync()
    {
        await using var context = db.NewContext();
        await context.MailAccounts.ExecuteDeleteAsync(Ct);
    }

    private async Task<MailAccount?> AccountAsync()
    {
        await using var context = db.NewContext();
        return await context.MailAccounts.AsNoTracking().SingleOrDefaultAsync(Ct);
    }

    private async Task<NotificationSetting?> SettingAsync()
    {
        await using var context = db.NewContext();
        return await context.NotificationSettings.AsNoTracking().SingleOrDefaultAsync(Ct);
    }

    [GeneratedRegex("<form method=\"post\"(?: action=\"([^\"]*)\")?[^>]*class=\"page__section\"")]
    private static partial Regex SwitchFormRegex();

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryRegex();
}
