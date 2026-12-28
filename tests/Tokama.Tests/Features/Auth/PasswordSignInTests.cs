using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tokama.Features.Auth;
using Tokama.Shared.Data;
using Tokama.Tests.Infrastructure;
using static Tokama.Tests.Features.Auth.AuthTestKit;
using static Tokama.Tests.Infrastructure.SignInTestClient;
using Account = Tokama.Shared.Data.Entities.Account;

namespace Tokama.Tests.Features.Auth;

/// <summary><c>/signin</c> through the real form, with its limit. The password and the count are per host and database.</summary>
public sealed class PasswordSignInTests(DatabaseFixture databases)
{
    private const string _wrong = "not the password at all";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<TestDb> NewDbAsync()
    {
        var db = new TestDb(databases);
        await db.InitializeAsync();
        return db;
    }

    private static TokamaWebFactory Start(
        TestDb db, Hooked? hasher = null, IReadOnlyDictionary<string, string?>? settings = null, DbFault? fault = null) =>
        new(db.ConnectionString, settings, TestSignIn.Cookie, Now, testServices: services =>
        {
            if (hasher is not null)
            {
                services.Replace(ServiceDescriptor.Singleton<IPasswordHasher<Account>>(hasher));
            }

            if (fault is not null)
            {
                services.ConfigureDbContext<TokamaDbContext>(o => o.AddInterceptors(fault));
            }
        });

    private static Task<HttpResponseMessage> SignInAsync(HttpClient client, string password = TestAccount.Password, string query = "") =>
        SubmitAsync(client, "/signin" + query, ("password", password));

    private static string? SetCookie(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? cookies.SingleOrDefault(c => c.StartsWith(name + "=", StringComparison.Ordinal))
            : null;

    private static async Task<string> TextAsync(HttpResponseMessage response) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(Ct));

    [Fact]
    public async Task The_right_password_signs_in_and_marks_the_browser_and_a_wrong_one_does_neither()
    {
        await using var db = await NewDbAsync();
        await using var app = Start(db);
        using var browser = app.CreateSignInClient();

        using var refused = await SignInAsync(browser, _wrong);
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        var html = await TextAsync(refused);
        Assert.Contains("That isn’t the password.", html, StringComparison.Ordinal);
        Assert.DoesNotContain(_wrong, html, StringComparison.Ordinal);
        Assert.Null(SetCookie(refused, "__Host-tokama"));
        Assert.Null(SetCookie(refused, "__Host-tokama-known"));

        using var done = await SignInAsync(browser);
        Assert.Equal("/today", Location(done));
        // Persistent, so it stays when the browser closes.
        Assert.Contains("expires=", SetCookie(done, "__Host-tokama")!.ToLowerInvariant(), StringComparison.Ordinal);
        var known = SetCookie(done, "__Host-tokama-known")!.ToLowerInvariant();
        foreach (var attribute in new[] { "max-age=34560000", "path=/", "secure", "httponly", "samesite=lax" })
        {
            Assert.Contains(attribute, known, StringComparison.Ordinal);
        }

        using var account = await browser.GetAsync("/settings/account", Ct);
        Assert.Equal(HttpStatusCode.OK, account.StatusCode);
        using var again = await browser.GetAsync("/signin", Ct);
        Assert.Equal("/today", Location(again));
    }

    [Theory]
    [InlineData("?returnUrl=%2Fsettings%2Faccount", "/settings/account")]
    [InlineData("?returnUrl=https%3A%2F%2Fevil.test%2F", "/today")]
    [InlineData("?returnUrl=%2F%2Fevil.test", "/today")]
    public async Task Sign_in_returns_only_to_a_local_path(string query, string target)
    {
        await using var db = await NewDbAsync();
        await using var app = Start(db);
        using var browser = app.CreateSignInClient();

        using var done = await SignInAsync(browser, query: query);

        Assert.Equal(target, Location(done));
    }

    [Fact]
    public async Task A_form_without_the_token_is_refused_and_takes_no_try()
    {
        await using var db = await NewDbAsync();
        var hasher = new Hooked();
        await using var app = Start(db, hasher);
        using var browser = app.CreateSignInClient();

        for (var i = 0; i < 10; i++)
        {
            using var refused = await browser.PostAsync("/signin", new FormUrlEncodedContent([new("password", _wrong)]), Ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        Assert.Equal(0, hasher.Checks);
        using var done = await SignInAsync(browser);
        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
    }

    [Fact]
    public async Task An_old_hash_is_made_anew_at_sign_in()
    {
        await using var db = await NewDbAsync();
        await using var context = db.NewContext();
        var old = TestAccount.Hash(TestAccount.Password, 1000);
        await TestAccount.SetAsync(context, old);
        await using var app = Start(db);
        using var browser = app.CreateSignInClient();

        using var done = await SignInAsync(browser);

        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        var now = await context.Accounts.Select(a => a.PasswordHash).SingleAsync(Ct);
        Assert.NotEqual(old, now);
        var hasher = new PasswordHasher<Account>(Options.Create(new PasswordHasherOptions { IterationCount = Password.Iterations }));
        Assert.Equal(PasswordVerificationResult.Success, hasher.VerifyHashedPassword(new Account(), now!, TestAccount.Password));
    }

    [Fact]
    public async Task A_password_that_changes_while_one_is_checked_is_not_overwritten_and_ends_that_session()
    {
        await using var db = await NewDbAsync();
        await using var context = db.NewContext();
        await TestAccount.SetAsync(context, TestAccount.Hash(TestAccount.Password, 1000));
        var other = TestAccount.Hash("the password set meanwhile", 1000);
        var hasher = new Hooked
        {
            // A change or a reset in another process: the hash and the session stamp change together.
            AfterCheck = () =>
            {
                using var meanwhile = db.NewContext();
                meanwhile.Accounts.ExecuteUpdate(
                    set => set.SetProperty(a => a.PasswordHash, other).SetProperty(a => a.SessionStamp, "another stamp"));
            },
        };
        await using var app = Start(db, hasher);
        using var browser = app.CreateSignInClient();

        using var done = await SignInAsync(browser);

        Assert.Equal(other, await context.Accounts.Select(a => a.PasswordHash).SingleAsync(Ct));
        using var account = await browser.GetAsync("/settings/account", Ct);
        Assert.Equal(HttpStatusCode.Redirect, account.StatusCode);
    }

    [Fact]
    public async Task The_sixth_wrong_try_pauses_sign_in_for_the_right_password_too_until_the_time_passes()
    {
        await using var db = await NewDbAsync();
        var hasher = new Hooked();
        await using var app = Start(db, hasher);
        using var browser = app.CreateSignInClient();
        var form = await browser.GetStringAsync("/signin?returnUrl=%2Fsettings%2Faccount", Ct);
        for (var i = 0; i < 5; i++)
        {
            using var wrong = await PostFormAsync(browser, "/signin", form, ("password", _wrong));
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        }

        app.Clock.Advance(TimeSpan.FromMinutes(2.5));
        using var paused = await PostFormAsync(browser, "/signin?returnUrl=%2Fsettings%2Faccount", form, ("password", TestAccount.Password));

        Assert.Equal(HttpStatusCode.TooManyRequests, paused.StatusCode);
        Assert.Equal(TimeSpan.FromMinutes(12.5), paused.Headers.RetryAfter!.Delta);
        Assert.Equal(5, hasher.Checks);
        var html = await TextAsync(paused);
        Assert.Contains("Sign-in is paused. Try again in 13 minutes.", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/signin?returnUrl=%2Fsettings%2Faccount\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"password\"", html, StringComparison.Ordinal);
        using var again = await browser.GetAsync("/signin", Ct);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Contains("Sign-in is paused.", await TextAsync(again), StringComparison.Ordinal);

        app.Clock.Advance(TimeSpan.FromMinutes(12.5));
        using var done = await SignInAsync(browser);
        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
    }

    [Fact]
    public async Task A_browser_that_signed_in_before_has_its_own_tries_and_an_altered_mark_is_a_strangers()
    {
        await using var db = await NewDbAsync();
        await using var app = Start(db);
        using var mine = app.CreateSignInClient();
        using var first = await SignInAsync(mine);
        var mark = SetCookie(first, "__Host-tokama-known")!.Split(';')[0];
        var token = await AntiforgeryTokenAsync(mine, "/settings/account");
        using var signedOut = await mine.PostAsync("/signout", new FormUrlEncodedContent([new("__RequestVerificationToken", token)]), Ct);

        using var stranger = app.CreateSignInClient();
        var strangerForm = await stranger.GetStringAsync("/signin", Ct);
        for (var i = 0; i < 5; i++)
        {
            using var wrong = await PostFormAsync(stranger, "/signin", strangerForm, ("password", _wrong));
        }

        using var refused = await PostFormAsync(stranger, "/signin", strangerForm, ("password", TestAccount.Password));
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);

        // The same address: the mark alone tells the two apart. It signs nobody in.
        using var protectedPage = await mine.GetAsync("/settings/account", Ct);
        Assert.Equal(HttpStatusCode.Redirect, protectedPage.StatusCode);
        using var back = await SignInAsync(mine);
        Assert.Equal(HttpStatusCode.Redirect, back.StatusCode);

        using var forger = app.CreateDefaultClient(new Uri("https://localhost"));
        var page = await forger.GetAsync("/signin", Ct);
        var antiforgery = SetCookie(page, "__Host-tokama-csrf")!.Split(';')[0];
        // One byte of the protected value, not one character: the last characters of base64 carry unused bits.
        var parts = mark.Split('=', 2);
        var bytes = Convert.FromBase64String(Uri.UnescapeDataString(parts[1]));
        bytes[bytes.Length / 2] ^= 1;
        var altered = parts[0] + "=" + Uri.EscapeDataString(Convert.ToBase64String(bytes));
        foreach (var (cookie, expected) in new[] { (mark, HttpStatusCode.OK), (altered, HttpStatusCode.TooManyRequests) })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/signin")
            {
                Content = new FormUrlEncodedContent(
                [
                    new("__RequestVerificationToken", Token(await page.Content.ReadAsStringAsync(Ct))),
                    new("password", _wrong),
                ]),
            };
            request.Headers.Add("Cookie", $"{antiforgery}; {cookie}");
            using var response = await forger.SendAsync(request, Ct);
            Assert.Equal(expected, response.StatusCode);
        }

        // The sign-in gave this browser a new id. Whoever copied the old mark uses up only the old id's ten.
        var copied = HttpStatusCode.OK;
        for (var i = 0; i < SignInTries.PerKnownBrowser && copied == HttpStatusCode.OK; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/signin")
            {
                Content = new FormUrlEncodedContent(
                [
                    new("__RequestVerificationToken", Token(await page.Content.ReadAsStringAsync(Ct))),
                    new("password", _wrong),
                ]),
            };
            request.Headers.Add("Cookie", $"{antiforgery}; {mark}");
            using var response = await forger.SendAsync(request, Ct);
            copied = response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, copied);
        var again = await AntiforgeryTokenAsync(mine, "/settings/account");
        using var signedOutAgain = await mine.PostAsync("/signout", new FormUrlEncodedContent([new("__RequestVerificationToken", again)]), Ct);
        using var still = await SignInAsync(mine);
        Assert.Equal(HttpStatusCode.Redirect, still.StatusCode);
    }

    [Fact]
    public async Task Twenty_wrong_passwords_at_once_are_checked_five_times()
    {
        await using var db = await NewDbAsync();
        var hasher = new Hooked();
        await using var app = Start(db, hasher);
        using var browser = app.CreateSignInClient();
        var form = await browser.GetStringAsync("/signin", Ct);

        var answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => PostFormAsync(browser, "/signin", form, ("password", _wrong))));

        Assert.Equal(5, hasher.Checks);
        Assert.Equal(15, answers.Count(a => a.StatusCode == HttpStatusCode.TooManyRequests));
        foreach (var answer in answers)
        {
            answer.Dispose();
        }
    }

    // RequestSizeLimit is Kestrel's: the in-memory test server has no body limit to set.
    [Theory]
    [InlineData("/signin")]
    [InlineData("/setup")]
    public async Task A_body_over_16_KB_is_never_checked_or_hashed(string path)
    {
        await using var db = await NewDbAsync();
        if (path == "/setup")
        {
            await using var context = db.NewContext();
            await TestAccount.SetAsync(context, null);
        }

        var hasher = new Hooked();
        await using var app = Start(db, hasher);
        app.UseKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0));
        app.StartServer();
        var address = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
            .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.Single();
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(address) };
        using var page = await client.GetAsync(path, Ct);
        var token = Token(await page.Content.ReadAsStringAsync(Ct));

        using var huge = await PostFormAsync(client, path, $"<input name=\"__RequestVerificationToken\" value=\"{token}\">", ("password", new string('x', 20_000)));

        Assert.True(huge.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge, huge.StatusCode.ToString());
        Assert.Equal(0, hasher.Checks);
        Assert.Equal(0, hasher.Hashes);
    }

    [Fact]
    public async Task No_password_and_no_hash_reaches_a_log_line_or_a_response_also_when_the_database_fails()
    {
        const string password = "canary-password-one";
        const string wrong = "another-secret-4h8d";
        await using var db = await NewDbAsync();
        await using var context = db.NewContext();
        var old = TestAccount.Hash(password, 1000);
        await TestAccount.SetAsync(context, old);
        var seen = new List<string>();
        // Every level, so that what the framework writes at Trace is read too.
        var failing = false;
        var refuse = new DbFault("account", () => DbFaults.Refused()) { Setting = "password_hash", Stays = true, Only = _ => failing };
        await using var app = Start(db, settings: TestLogs.Everything, fault: refuse);
        using var browser = app.CreateSignInClient();

        async Task Note(HttpResponseMessage response)
        {
            using (response)
            {
                seen.Add(response.Headers.ToString());
                seen.Add(await TextAsync(response));
            }
        }

        await Note(await SignInAsync(browser, wrong));

        // The rehash fails in the database, with both hashes in its parameters.
        failing = true;
        var failed = await SignInAsync(browser, password);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        await Note(failed);
        Assert.True(refuse.Happened);
        failing = false;

        await Note(await SignInAsync(browser, password));
        var hash = await context.Accounts.Select(a => a.PasswordHash).SingleAsync(Ct);

        // In the address it is no password: only the form is read.
        using var other = app.CreateSignInClient();
        using var inAddress = await PostFormAsync(other, "/signin?password=" + password, await other.GetStringAsync("/signin", Ct));
        Assert.DoesNotContain("Location", inAddress.Headers.Select(h => h.Key));

        var everything = seen.Concat(app.Logs.Lines).ToList();
        Assert.Contains(LogLevel.Trace, app.Logs.Levels);
        Assert.Contains(app.Logs.Lines, line => line.Contains("wrong password was refused", StringComparison.Ordinal));
        foreach (var needle in new[] { password, wrong, old, hash! })
        {
            Assert.DoesNotContain(everything, line => line.Contains(needle, StringComparison.Ordinal));
        }
    }

    /// <summary>The real hasher, counted, with a step of the test's after a check.</summary>
    private sealed class Hooked : IPasswordHasher<Account>
    {
        private readonly PasswordHasher<Account> _real = new(Options.Create(new PasswordHasherOptions { IterationCount = Password.Iterations }));
        private int _checks;
        private int _hashes;

        public int Checks => _checks;

        public int Hashes => _hashes;

        public Action? AfterCheck { get; init; }

        public string HashPassword(Account user, string password)
        {
            Interlocked.Increment(ref _hashes);
            return _real.HashPassword(user, password);
        }

        public PasswordVerificationResult VerifyHashedPassword(Account user, string hashedPassword, string providedPassword)
        {
            Interlocked.Increment(ref _checks);
            var result = _real.VerifyHashedPassword(user, hashedPassword, providedPassword);
            AfterCheck?.Invoke();
            return result;
        }
    }
}
