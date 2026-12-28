using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Auth;
using Tokama.Features.Saves;
using Tokama.Tests.Infrastructure;
using static Tokama.Tests.Infrastructure.SignInTestClient;

namespace Tokama.Tests.Features.Auth;

/// <summary>A session cookie and a code of the extension work while the account holds the stamp they were made with.</summary>
public sealed class SessionStampTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _new = "another long password";

    private static readonly DateTimeOffset _now = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("password change")]
    [InlineData("sign out everywhere")]
    [InlineData("reset")]
    [InlineData("reset and setup")]
    public async Task Every_way_to_end_sessions_ends_an_open_one_and_a_connected_extension(string way)
    {
        await using var app = Start();
        using var browser = await SignedInAsync(app);
        using var extension = await ExtensionAsync(app);
        Assert.Equal(HttpStatusCode.OK, await OpenAsync(browser));
        Assert.Equal(HttpStatusCode.OK, await SaveAsync(extension, "before"));

        switch (way)
        {
            case "password change":
                using (var other = await SignedInAsync(app))
                using (var changed = await SubmitAsync(other, "/settings/account", ("current", TestAccount.Password), ("new", _new)))
                {
                    Assert.Equal(HttpStatusCode.Redirect, changed.StatusCode);
                    Assert.Equal(HttpStatusCode.OK, await OpenAsync(other));
                }

                break;
            case "sign out everywhere":
                using (var other = await SignedInAsync(app))
                {
                    await SignOutEverywhereAsync(other);
                }

                break;
            default:
                await using (var scope = app.Services.CreateAsyncScope())
                {
                    await scope.ServiceProvider.GetRequiredService<PasswordReset>().RunAsync();
                }

                if (way == "reset and setup")
                {
                    Assert.Equal(HttpStatusCode.Redirect, await OpenAsync(browser));
                    using var other = app.CreateSignInClient();
                    using var done = await SubmitAsync(other, "/setup", ("password", _new), ("time", "08:30"), ("timeZone", "Europe/Berlin"));
                    Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
                    Assert.Equal(HttpStatusCode.OK, await OpenAsync(other));
                }

                break;
        }

        Assert.Equal(HttpStatusCode.Redirect, await OpenAsync(browser));
        Assert.Equal(HttpStatusCode.Unauthorized, await SaveAsync(extension, "after"));
    }

    [Fact]
    public async Task Each_sign_lefteverywhere_writes_another_stamp()
    {
        await using var app = Start();
        var stamps = new List<string?> { await StampAsync() };
        for (var i = 0; i < 2; i++)
        {
            using var browser = await SignedInAsync(app);
            await SignOutEverywhereAsync(browser);
            stamps.Add(await StampAsync());
        }

        Assert.Equal(3, stamps.Distinct().Count());
    }

    [Fact]
    public async Task A_code_withlefta_stamp_or_withlefta_password_to_go_with_it_opens_nothing()
    {
        await using var app = Start();
        using var extension = await ExtensionAsync(app);
        Assert.Equal(HttpStatusCode.OK, await SaveAsync(extension, "before"));
        await using var context = db.NewContext();

        // Empty on the code alone, and then on both sides: two empty stamps are not the same stamp.
        await context.ExtensionTokens.ExecuteUpdateAsync(set => set.SetProperty(t => t.SessionStamp, ""), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, await SaveAsync(extension, "empty-code"));
        await context.Accounts.ExecuteUpdateAsync(set => set.SetProperty(a => a.SessionStamp, ""), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, await SaveAsync(extension, "empty-both"));

        await context.ExtensionTokens.ExecuteUpdateAsync(set => set.SetProperty(t => t.SessionStamp, TestAccount.Stamp), Ct);
        await TestAccount.RemovePasswordAsync(context);
        Assert.Equal(HttpStatusCode.Unauthorized, await SaveAsync(extension, "no-password"));
    }

    private TokamaWebFactory Start() => new(db.ConnectionString, signIn: TestSignIn.Cookie, clockStart: _now);

    /// <summary>
    /// Antiforgery binds a form's token to the name in the session. The name is the same in every session, so the form
    /// that was open before is still taken. "Sign out everywhere" also changes the stamp.
    /// </summary>
    [Theory]
    [InlineData("/signout")]
    [InlineData("/settings/account/signout-all")]
    public async Task A_form_that_was_open_before_a_new_sign_in_is_still_taken(string signOut)
    {
        await using var app = Start();
        using var browser = await SignedInAsync(app);
        var openForm = await browser.GetStringAsync("/settings/account", Ct);

        using (var left = await PostFormAsync(browser, signOut, openForm))
        {
            Assert.Equal(HttpStatusCode.Redirect, left.StatusCode);
        }

        Assert.Equal(HttpStatusCode.Redirect, await OpenAsync(browser));
        using (var again = await SubmitAsync(browser, "/signin", ("password", TestAccount.Password)))
        {
            Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
        }

        using var posted = await PostFormAsync(browser, "/settings/account", openForm, ("current", TestAccount.Password), ("new", _new));

        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
    }

    private async Task<string?> StampAsync()
    {
        await using var context = db.NewContext();
        return await context.Accounts.Select(a => a.SessionStamp).SingleAsync(Ct);
    }

    private static async Task<HttpClient> SignedInAsync(TokamaWebFactory app)
    {
        var browser = app.CreateSignInClient();
        using var done = await SubmitAsync(browser, "/signin", ("password", TestAccount.Password));
        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        return browser;
    }

    // A code made in a session with the current stamp, and used once by the extension, so it does not run out.
    private async Task<HttpClient> ExtensionAsync(TokamaWebFactory app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var (token, _) = await scope.ServiceProvider.GetRequiredService<ExtensionTokens>()
            .CreateAsync(await StampAsync(), Ct);
        await using var context = db.NewContext();
        Assert.Equal(1, await context.ExtensionTokens.ExecuteUpdateAsync(set => set.SetProperty(t => t.ConnectedAt, _now), Ct));
        var client = app.CreateSignInClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Assert.IsType<string>(token));
        return client;
    }

    private static async Task SignOutEverywhereAsync(HttpClient browser)
    {
        var page = await browser.GetStringAsync("/settings/account", Ct);
        using var done = await PostFormAsync(browser, "/settings/account/signout-all", page);
        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
    }

    private static async Task<HttpStatusCode> OpenAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/settings/account", Ct);
        return response.StatusCode;
    }

    private static async Task<HttpStatusCode> SaveAsync(HttpClient extension, string page)
    {
        using var response = await extension.PostAsJsonAsync(
            "/api/saves", new { url = "https://example.org/" + page, title = "A title", kind = "page" }, Ct);
        return response.IsSuccessStatusCode ? HttpStatusCode.OK : response.StatusCode;
    }
}
