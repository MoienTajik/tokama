using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Saves;

/// <summary>Who the save endpoints let in, what a token cannot open, and what protects the endpoints.</summary>
public sealed class SaveAuthTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task AssertSignedOutAsync(HttpClient client)
    {
        using var post = await SaveHarness.PostAsync(client, SaveHarness.Page("https://example.org/a"));
        using var delete = await client.DeleteAsync("/api/saves/1", Ct);

        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized), (post.StatusCode, delete.StatusCode));
        Assert.Null(post.Headers.Location);
        Assert.Empty(await post.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Without_a_known_token_both_endpoints_are_401()
    {
        await using var h = SaveHarness.Create(db);
        var token = await h.CreateTokenAsync();

        using var none = h.Client(null);
        await AssertSignedOutAsync(none);
        using var unknown = h.Client("tks_" + new string('A', 43));
        await AssertSignedOutAsync(unknown);
        using var otherWord = h.Client(null);
        otherWord.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Token", token);
        await AssertSignedOutAsync(otherWord);

        // Revoking the token works at once.
        using var client = h.Client(token);
        var id = Assert.Single(await h.TokensAsync(t => t.ListAsync(Ct))).Id;
        using var before = await SaveHarness.PostAsync(client, SaveHarness.Page("https://example.org/before"));
        await h.TokensAsync(async t => { await t.RevokeAsync(id, Ct); return 0; });
        await AssertSignedOutAsync(client);

        Assert.Equal(HttpStatusCode.Created, before.StatusCode);
        Assert.Single(await h.SavesAsync());
    }

    [Fact]
    public async Task Signing_out_everywhere_ends_every_token()
    {
        await using var h = SaveHarness.Create(db, ("Saves:MaxTokens", "1"));
        using var client = h.Client(await h.CreateTokenAsync());
        using var session = h.Factory.CreateSignInClient();
        await SignInTestClient.SignInAsAsync(session);

        var account = await session.GetStringAsync("/settings/account", Ct);
        using var signedOut = await SignInTestClient.PostFormAsync(session, "/settings/account/signout-all", account);

        Assert.Equal(HttpStatusCode.Redirect, signedOut.StatusCode);
        await AssertSignedOutAsync(client);
        Assert.Empty(await h.TokensAsync(tokens => tokens.ListAsync(Ct)));

        // The dead token no longer counts toward the limit of one, and its row goes.
        using var next = h.Client(await h.CreateTokenAsync());
        await SaveHarness.ReadAsync(await SaveHarness.PostAsync(next, SaveHarness.Page("https://example.org/again")), HttpStatusCode.Created);
        Assert.Equal(1, await h.TokenCountAsync());
    }

    [Fact]
    public async Task The_session_cookie_does_not_open_the_save_endpoints_and_a_token_opens_nothing_else()
    {
        await using var h = SaveHarness.Create(db);

        using var session = h.Factory.CreateSignInClient();
        await SignInTestClient.SignInAsAsync(session);
        using var signedIn = await session.GetAsync("/settings/account", Ct);
        Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        await AssertSignedOutAsync(session);

        using var client = h.Client(await h.CreateTokenAsync());
        using var today = await client.GetAsync("/today", Ct);
        using var account = await client.GetAsync("/settings/account", Ct);
        using var feedback = await client.PostAsJsonAsync("/api/feedback", new { pickId = 1, action = "click" }, Ct);

        Assert.Equal((HttpStatusCode.Redirect, HttpStatusCode.Redirect), (today.StatusCode, account.StatusCode));
        Assert.StartsWith("/signin", today.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.StartsWith("/signin", account.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, feedback.StatusCode);
        Assert.Empty(await h.SavesAsync());
    }

    [Fact]
    public async Task The_token_text_is_in_no_log_line_and_no_table()
    {
        await using var h = SaveHarness.Create(db,
            ("Logging:LogLevel:Default", "Trace"),
            ("Logging:LogLevel:Microsoft.AspNetCore", "Trace"),
            ("Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Command", "Information"));
        var token = await h.CreateTokenAsync();
        var secret = token["tks_".Length..];
        using var client = h.Client(token);

        var (id, _) = await SaveHarness.ReadAsync(
            await SaveHarness.PostAsync(client, SaveHarness.Page("https://example.org/url-marker", "title-marker", string.Concat(Enumerable.Repeat("text-marker ", 30)))),
            HttpStatusCode.Created);
        using var undone = await client.DeleteAsync($"/api/saves/{id}", Ct);

        Assert.StartsWith("tks_", token, StringComparison.Ordinal);
        Assert.Equal(43, secret.Length);
        var lines = h.Factory.Logs.Lines;
        Assert.Contains(lines, l => l.Contains($"Saved {id}", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains($"Undid save {id}", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains(secret, StringComparison.Ordinal));
        Assert.All(["title-marker", "url-marker", "text-marker"], marker =>
            Assert.DoesNotContain(lines, l => l.Contains(marker, StringComparison.Ordinal)));

        // Reads every table of the database, which only Postgres can be asked this way.
        await using var source = NpgsqlDataSource.Create(db.ConnectionString);
        await using var count = source.CreateCommand("SELECT count(*) FROM pg_tables WHERE schemaname = 'public'");
        var tables = (long)(await count.ExecuteScalarAsync(Ct))!;
        await using var search = source.CreateCommand(
            """
            SELECT coalesce(sum((xpath('/row/c/text()', query_to_xml(format(
                'SELECT count(*) AS c FROM %I t WHERE position(%L in t::text) > 0', tablename, $1), false, true, '')))[1]::text::bigint), 0)::bigint
            FROM pg_tables WHERE schemaname = 'public'
            """);
        search.Parameters.Add(new NpgsqlParameter { Value = secret });
        var holding = (long)(await search.ExecuteScalarAsync(Ct))!;
        Assert.True(tables > 20);
        Assert.Equal(0, holding);
    }

    [Fact]
    public async Task A_user_has_at_most_5_tokens()
    {
        await using var h = SaveHarness.Create(db);

        // A code becomes a browser when its extension connects with it; until then the next code replaces it.
        for (var i = 0; i < 4; i++)
        {
            await h.CreateTokenAsync();
            await h.ConnectTokensAsync();
        }

        // Presses at the same moment leave one unused code, so five rows.
        var made = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => h.TokensAsync(t => t.CreateAsync(TestAccount.Stamp, Ct))));
        Assert.All(made, t => Assert.NotNull(t.Token));
        Assert.Equal(5, (await h.TokensAsync(t => t.ListAsync(Ct))).Count);
        await h.ConnectTokensAsync();
        var sixth = await h.TokensAsync(t => t.CreateAsync(TestAccount.Stamp, Ct));

        Assert.Null(sixth.Token);
        Assert.Equal(5, (await h.TokensAsync(t => t.ListAsync(Ct))).Count);
    }

    [Fact]
    public async Task One_address_is_slowed_down_before_its_token_is_looked_up()
    {
        await using var h = SaveHarness.Create(db, ("Saves:RequestsPerMinute", "3"));
        using var guesser = h.Client("tks_guess");

        await AssertSignedOutAsync(guesser);
        using var third = await guesser.DeleteAsync("/api/saves/1", Ct);
        using var post = await SaveHarness.PostAsync(guesser, SaveHarness.Page("https://example.org/a"));
        using var delete = await guesser.DeleteAsync("/api/saves/1", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, third.StatusCode);
        Assert.Equal((HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests), (post.StatusCode, delete.StatusCode));
        Assert.InRange(post.Headers.RetryAfter!.Delta!.Value, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(1));
    }

    // Over Kestrel: the test server does not enforce a body limit.
    [Fact]
    public async Task A_body_over_1_MiB_is_413()
    {
        await using var h = SaveHarness.Create(db);
        h.Factory.UseKestrel(0);
        h.Factory.StartServer();
        var token = await h.CreateTokenAsync();
        var address = h.Factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient(new SocketsHttpHandler()) { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/saves")
        {
            Content = JsonContent.Create(SaveHarness.Page("https://example.org/big", text: new string('a', 1024 * 1024))),
        };
        request.Headers.ExpectContinue = true;

        using var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Empty(await h.SavesAsync());
    }

    [Fact]
    public async Task With_the_feature_off_there_is_no_endpoint()
    {
        await using var h = SaveHarness.Create(db, ("Saves:Enabled", "false"));
        using var client = h.Client("tks_any");

        using var post = await SaveHarness.PostAsync(client, SaveHarness.Page("https://example.org/a"));

        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
    }
}
