using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Saves;

/// <summary>
/// What an extension of any version relies on: the code of the settings page works once and for a short time, and
/// every answer under <c>/api</c> names its level.
/// </summary>
public sealed class ExtensionConnectionTextTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _path = "/api/saves/connection";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> ConnectAsync(HttpClient client) =>
        client.PostAsJsonAsync(_path, new { browser = "Brave", system = "Linux" }, Ct);

    /// <summary>The code to keep, from the answer to a first connection.</summary>
    private static async Task<string> NewCodeAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            var reply = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            var code = Assert.Single(reply.EnumerateObject());
            Assert.Equal("code", code.Name);
            Assert.Matches("^tks_[A-Za-z0-9_-]{43}$", code.Value.GetString()!);
            return code.Value.GetString()!;
        }
    }

    private static async Task<HttpStatusCode> StatusAsync(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        return response.StatusCode;
    }

    private static Task<HttpStatusCode> SaveStatusAsync(HttpClient client, string url = "https://example.org/a") =>
        StatusAsync(SaveHarness.PostAsync(client, SaveHarness.Page(url)));

    [Fact]
    public async Task The_first_connection_gives_a_new_code_and_the_pasted_one_is_dead()
    {
        await using var h = SaveHarness.Create(db);
        var pasted = await h.CreateUnusedTokenAsync();
        using var first = h.Client(pasted);
        h.Factory.Clock.Advance(TimeSpan.FromMinutes(3));

        var code = await NewCodeAsync(await ConnectAsync(first));

        Assert.NotEqual(pasted, code);
        var row = Assert.Single(await h.TokensAsync(t => t.ListAsync(Ct)));
        Assert.Equal((h.Factory.Clock.GetDbNow(), ExtensionBrowser.Brave, ExtensionSystem.Linux), (row.ConnectedAt, row.Browser, row.System));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(ConnectAsync(first)));
        Assert.Equal(HttpStatusCode.Unauthorized, await SaveStatusAsync(first));

        using var extension = h.Client(code);
        Assert.Equal(HttpStatusCode.Created, await SaveStatusAsync(extension));
        using var again = await ConnectAsync(extension);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        Assert.Empty(await again.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.Created, await SaveStatusAsync(extension, "https://example.org/b"));
    }

    [Fact]
    public async Task A_code_that_never_connected_does_nothing_else()
    {
        await using var h = SaveHarness.Create(db);
        using var connected = h.Client(await h.CreateTokenAsync());
        var (saved, _) = await SaveHarness.ReadAsync(
            await SaveHarness.PostAsync(connected, SaveHarness.Page("https://example.org/kept")), HttpStatusCode.Created);
        using var unused = h.Client(await h.CreateUnusedTokenAsync());

        Assert.Equal(HttpStatusCode.Unauthorized, await SaveStatusAsync(unused));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(unused.DeleteAsync($"/api/saves/{saved}", Ct)));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(unused.DeleteAsync(_path, Ct)));

        var save = Assert.Single(await h.SavesAsync());
        Assert.Equal(saved, save.Id);
        Assert.Equal(2, await h.TokenCountAsync());
        Assert.Equal(1, await h.TokenCountAsync(t => t.ConnectedAt == null && t.LastUsedAt == null));
    }

    [Theory]
    [InlineData(14 * 60 + 59, HttpStatusCode.OK)]
    [InlineData(15 * 60, HttpStatusCode.Unauthorized)]
    public async Task A_code_that_nobody_used_stops_working_after_15_minutes(int seconds, HttpStatusCode expected)
    {
        await using var h = SaveHarness.Create(db);
        using var connected = h.Client(await h.CreateTokenAsync());
        using var pasted = h.Client(await h.CreateUnusedTokenAsync()); // after it: a press replaces an unused one
        h.Factory.Clock.Advance(TimeSpan.FromSeconds(seconds));

        Assert.Equal(expected, await StatusAsync(ConnectAsync(pasted)));
        Assert.Equal(HttpStatusCode.Created, await SaveStatusAsync(connected));
    }

    [Fact]
    public async Task Two_browsers_with_one_text_at_once_leave_one_connected()
    {
        // Both requests are signed in before either one changes the row.
        var both = new BothBeforeTheExchange();
        await using var h = SaveHarness.CreateWith(db, s => s.ConfigureDbContext<TokamaDbContext>(o => o.AddInterceptors(both)));
        var pasted = await h.CreateUnusedTokenAsync();
        using var first = h.Client(pasted);
        using var second = h.Client(pasted);
        both.Armed = true;

        var answers = await Task.WhenAll(ConnectAsync(first), ConnectAsync(second));

        var won = Assert.Single(answers, a => a.StatusCode == HttpStatusCode.OK);
        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.Unauthorized);
        using var extension = h.Client(await NewCodeAsync(won));
        Assert.Equal(HttpStatusCode.Created, await SaveStatusAsync(extension));
        Assert.Equal(1, await h.TokenCountAsync());
    }

    [Fact]
    public async Task Sign_out_everywhere_ends_a_text_that_nobody_used()
    {
        await using var h = SaveHarness.Create(db);
        using var pasted = h.Client(await h.CreateUnusedTokenAsync());
        await using (var context = db.NewContext())
        {
            await context.Accounts.ExecuteUpdateAsync(set => set.SetProperty(a => a.SessionStamp, "another stamp"), Ct);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(ConnectAsync(pasted)));
    }

    [Fact]
    public async Task No_log_line_names_either_code()
    {
        await using var h = SaveHarness.Create(
            db, ("Logging:LogLevel:Default", "Trace"), ("Logging:LogLevel:Microsoft.AspNetCore", "Trace"),
            ("Logging:LogLevel:Microsoft.EntityFrameworkCore", "Trace"));
        var pasted = await h.CreateUnusedTokenAsync();
        using var first = h.Client(pasted);

        var code = await NewCodeAsync(await ConnectAsync(first));
        using var extension = h.Client(code);
        Assert.Equal(HttpStatusCode.NoContent, await StatusAsync(ConnectAsync(extension)));

        Assert.Contains(h.Factory.Logs.Lines, l => l.Contains(_path, StringComparison.Ordinal));
        Assert.DoesNotContain(h.Factory.Logs.Lines, l => l.Contains(pasted[4..], StringComparison.Ordinal));
        Assert.DoesNotContain(h.Factory.Logs.Lines, l => l.Contains(code[4..], StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_field_that_the_server_does_not_know_is_ignored()
    {
        await using var h = SaveHarness.Create(db);
        using var pasted = h.Client(await h.CreateUnusedTokenAsync());

        using var extension = h.Client(await NewCodeAsync(await pasted.PostAsJsonAsync(
            _path, new { browser = "Brave", system = "Linux", later = new { more = 1 } }, Ct)));
        var page = new { url = "https://example.org/a", title = "A title", kind = "page", text = (string?)null, later = "x" };

        Assert.Equal(HttpStatusCode.Created, await StatusAsync(SaveHarness.PostAsync(extension, page)));
    }

    [Fact]
    public async Task Every_answer_under_api_names_the_level()
    {
        var failing = new FailsWhenTold();
        await using var h = SaveHarness.CreateWith(db, s => s.ConfigureDbContext<TokamaDbContext>(o => o.AddInterceptors(failing)));
        using var extension = h.Client(await h.CreateTokenAsync());
        using var pasted = h.Client(await h.CreateUnusedTokenAsync());
        using var nobody = h.Client(null);
        var seen = new List<HttpStatusCode>();

        async Task LevelAsync(Task<HttpResponseMessage> request)
        {
            using var response = await request;
            Assert.Equal("1", Assert.Single(response.Headers.GetValues("Tokama-Api")));
            seen.Add(response.StatusCode);
        }

        await LevelAsync(SaveHarness.PostAsync(extension, SaveHarness.Page("https://example.org/a")));
        await LevelAsync(SaveHarness.PostAsync(extension, SaveHarness.Page("https://example.org/a")));
        await LevelAsync(ConnectAsync(extension));
        await LevelAsync(ConnectAsync(pasted));
        await LevelAsync(SaveHarness.PostAsync(extension, new { kind = "page" }));
        await LevelAsync(SaveHarness.PostAsync(nobody, SaveHarness.Page("https://example.org/a")));
        await LevelAsync(nobody.GetAsync("/api/no-such-thing", Ct));
        failing.Armed = true;
        await LevelAsync(SaveHarness.PostAsync(extension, SaveHarness.Page("https://example.org/fails")));

        Assert.Equal(
            [
                HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.NoContent, HttpStatusCode.OK, HttpStatusCode.BadRequest,
                HttpStatusCode.Unauthorized, HttpStatusCode.NotFound, HttpStatusCode.InternalServerError,
            ],
            seen);
        using var onAPage = await nobody.GetAsync("/signin", Ct);
        Assert.False(onAPage.Headers.Contains("Tokama-Api"));
    }

    [Fact]
    public async Task A_refusal_for_too_many_requests_or_too_large_a_body_names_the_level()
    {
        await using var h = SaveHarness.Create(db, ("Saves:RequestsPerMinute", "2"));
        h.Factory.UseKestrel(0); // the test server does not enforce a body limit
        h.Factory.StartServer();
        var token = await h.CreateTokenAsync();
        var address = h.Factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient(new SocketsHttpHandler()) { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var large = new HttpRequestMessage(HttpMethod.Post, "/api/saves")
        {
            Content = JsonContent.Create(SaveHarness.Page("https://example.org/big", text: new string('a', 1024 * 1024))),
        };
        large.Headers.ExpectContinue = true;

        using var tooLarge = await client.SendAsync(large, Ct);
        using var second = await ConnectAsync(client);
        using var third = await ConnectAsync(client);

        Assert.Equal(
            (HttpStatusCode.RequestEntityTooLarge, HttpStatusCode.TooManyRequests), (tooLarge.StatusCode, third.StatusCode));
        Assert.All([tooLarge, third], r => Assert.Equal("1", Assert.Single(r.Headers.GetValues("Tokama-Api"))));
    }

    private sealed class BothBeforeTheExchange : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrived;

        public bool Armed { get; set; }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Armed && command.CommandText.StartsWith("UPDATE extension_tokens", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref _arrived) == 2)
                {
                    _both.SetResult();
                }

                await _both.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }

            return result;
        }
    }

    private sealed class FailsWhenTold : DbCommandInterceptor
    {
        public bool Armed { get; set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default) =>
            Armed ? throw new TimeoutException("the database went away") : ValueTask.FromResult(result);
    }
}
