using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Saves;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Saves;

/// <summary>What <c>POST</c> and <c>DELETE /api/saves</c> store and refuse.</summary>
public sealed class SaveApiTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly string _longText = new('a', 300);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_page_is_stored_cleaned_and_cut()
    {
        await using var h = SaveHarness.Create(db);
        using var client = h.Client(await h.CreateTokenAsync());
        await h.CreateTokenAsync();
        var text = "  " + string.Concat(Enumerable.Repeat("abcd ", 20_010)); // with "<script> " 100,058 characters and 20,011 words

        var (id, state) = await SaveHarness.ReadAsync(
            await SaveHarness.PostAsync(client, SaveHarness.Page("HTTPS://Example.ORG/a/?utm_source=x#part", "  A\0 <script>x</script>\n title ", "<script>\0 " + text)),
            HttpStatusCode.Created);

        Assert.Equal("saved", state);
        var save = Assert.Single(await h.SavesAsync());
        Assert.Equal(id, save.Id);
        Assert.Equal("https://example.org/a/?utm_source=x#part", save.Url);
        Assert.Equal("https://example.org/a", save.CanonicalUrl);
        // Markup is text here, not HTML: it stays, and every page escapes it.
        Assert.Equal("A <script>x</script> title", save.Title);
        Assert.Equal((SaveKind.Page, (short)88, true), (save.Kind, save.ReadMinutes, save.Truncated));
        Assert.Equal(h.Factory.Clock.GetUtcNow(), save.SavedAt, TimeSpan.FromMilliseconds(1));
        var stored = await h.TextAsync(id);
        Assert.Equal(100_000, stored!.Text.Length);
        Assert.StartsWith("<script> abcd abcd", stored.Text, StringComparison.Ordinal);
        Assert.DoesNotContain('\0', stored.Text);
        Assert.Null(stored.Segments);

        // Only the token that signed the request in is marked.
        var tokens = await h.TokensAsync(t => t.ListAsync(Ct));
        Assert.Equal(h.Factory.Clock.GetUtcNow(), tokens[1].LastUsedAt!.Value, TimeSpan.FromMilliseconds(1));
        Assert.Null(tokens[0].LastUsedAt);
    }

    // The extension cuts at 100,000 UTF-16 units, white space included; cleaning then makes the text much shorter.
    [Theory]
    [InlineData("page", 99_999, false)]
    [InlineData("page", 100_000, true)]
    [InlineData("video", 99_999, false)]
    [InlineData("video", 100_000, true)]
    public async Task A_text_that_arrives_at_the_cap_is_marked_as_cut(string kind, int received, bool truncated)
    {
        await using var h = SaveHarness.Create(db);
        var client = await h.ExtensionAsync();
        const string url = "https://example.org/cap";
        object body;
        if (kind == "page")
        {
            body = SaveHarness.Page(url, text: string.Concat(Enumerable.Repeat("ab" + new string('\n', 98), 1000))[..received]);
        }
        else
        {
            // 100 segments and the 99 spaces that join them.
            var segments = Enumerable.Range(0, 100)
                .Select(i => new { t = i, text = "ab" + new string(' ', (i == 0 ? received - 99_999 : 0) + 997) })
                .ToArray();
            body = new { url, kind, segments };
        }

        var (id, _) = await SaveHarness.ReadAsync(await SaveHarness.PostAsync(client, body), HttpStatusCode.Created);

        Assert.Equal(truncated, Assert.Single(await h.SavesAsync()).Truncated);
        Assert.InRange((await h.TextAsync(id))!.Text.Length, 200, 3000);
    }

    [Theory]
    [InlineData(199, false)]
    [InlineData(200, true)]
    public async Task A_text_is_kept_from_200_characters(int length, bool kept)
    {
        await using var h = SaveHarness.Create(db);
        var client = await h.ExtensionAsync();

        var (id, _) = await SaveHarness.ReadAsync(
            await SaveHarness.PostAsync(client, SaveHarness.Page("https://example.org/min", text: new string('a', length))),
            HttpStatusCode.Created);

        Assert.Equal(kept, await h.TextAsync(id) is not null);
    }

    [Fact]
    public async Task A_video_is_stored_as_joined_text_with_the_offset_of_each_segment()
    {
        await using var h = SaveHarness.Create(db);
        var client = await h.ExtensionAsync();
        var first = "héllo 😀 " + new string('b', 200); // 208 code points
        object[] segments = [new { t = 0, text = first }, new { t = 5, text = " \0 " }, new { t = 61, text = "  last\n words " }];

        var (id, _) = await SaveHarness.ReadAsync(
            await SaveHarness.PostAsync(client, new { url = "https://video.example/watch?v=1", title = "", kind = "video", segments }),
            HttpStatusCode.Created);

        var save = Assert.Single(await h.SavesAsync());
        Assert.Equal(("video.example", SaveKind.Video, (short)2, false), (save.Title, save.Kind, save.ReadMinutes, save.Truncated));
        var stored = await h.TextAsync(id);
        Assert.Equal(first + " last words", stored!.Text);
        Assert.Equal([[0, 0], [209, 61]], JsonSerializer.Deserialize<int[][]>(stored.Segments!)!);

        // 101 segments of 1,000 characters: the last one starts past the cut.
        var many = Enumerable.Range(0, 101).Select(i => new { t = i, text = new string('c', 1000) });
        var (cut, _) = await SaveHarness.ReadAsync(
            await SaveHarness.PostAsync(client, new { url = "https://video.example/watch?v=2", kind = "video", segments = many }),
            HttpStatusCode.Created);

        stored = await h.TextAsync(cut);
        Assert.Equal(100_000, stored!.Text.Length);
        var starts = JsonSerializer.Deserialize<int[][]>(stored.Segments!)!;
        Assert.Equal(100, starts.Length);
        Assert.Equal([99 * 1001, 99], starts[^1]);
        Assert.True((await h.SavesAsync())[1].Truncated);
    }

    [Theory]
    [InlineData("page", """ "text": "too short" """)]
    [InlineData("video", """ "segments": null """)]
    public async Task A_save_with_under_200_characters_has_no_text_row(string kind, string body)
    {
        await using var h = SaveHarness.Create(db);
        var client = await h.ExtensionAsync();
        using var content = new StringContent(
            $$"""{ "url": "https://example.org/short", "kind": "{{kind}}", {{body}} }""", System.Text.Encoding.UTF8, "application/json");

        var (id, _) = await SaveHarness.ReadAsync(await client.PostAsync("/api/saves", content, Ct), HttpStatusCode.Created);

        Assert.Single(await h.SavesAsync());
        Assert.Null(await h.TextAsync(id));
    }

    [Fact]
    public async Task The_same_page_is_saved_once()
    {
        await using var h = SaveHarness.Create(db);
        var client = await h.ExtensionAsync();

        var replies = await Task.WhenAll(Enumerable.Range(0, 4).Select(
            _ => SaveHarness.PostAsync(client, SaveHarness.Page("https://example.org/a", "first", _longText))));
        var (id, state) = await SaveHarness.ReadAsync(
            await SaveHarness.PostAsync(client, SaveHarness.Page("https://EXAMPLE.org/a/?utm_medium=y", "second", new string('z', 400))),
            HttpStatusCode.OK);

        Assert.Equal("already_saved", state);
        Assert.Single(replies, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(3, replies.Count(r => r.StatusCode == HttpStatusCode.OK));
        var save = Assert.Single(await h.SavesAsync());
        Assert.Equal((id, "first"), (save.Id, save.Title));
        Assert.Equal(_longText, (await h.TextAsync(id))!.Text);
    }

    public static TheoryData<string> BadBodies()
    {
        static string Url(string? url) => JsonSerializer.Serialize(new { url, kind = "page" });
        static string Video(string segments) => $$"""{ "url": "https://example.org/v", "kind": "video", "segments": [{{segments}}] }""";

        return new(
            Url(null),
            Url("javascript:alert(1)"),
            Url("file:///etc/passwd"),
            Url("ftp://example.org/a"),
            Url("http://user:pass@host/"),
            Url("/relative"),
            Url("//example.org/a"),
            Url("https://\u00AD/"),
            Url("https://example.org/" + new string('a', 2029)), // 2,049 characters
            Url("https://example.org/" + new string('é', 400)), // over 2,048 once escaped
            """{ "url": "https://example.org/a" }""",
            """{ "url": "https://example.org/a", "kind": "pdf" }""",
            """{ "url": "https://example.org/a", "kind": "page", "text": 5 }""",
            Video("null"),
            Video("""{ "text": "a" }"""),
            Video("""{ "t": -1, "text": "a" }"""),
            Video("""{ "t": 86401, "text": "a" }"""),
            Video("""{ "t": 1.5, "text": "a" }"""),
            Video("""{ "t": 1 }"""),
            Video($$"""{ "t": 1, "text": "{{new string('a', 1001)}}" }"""),
            Video(string.Join(',', Enumerable.Repeat("""{"t":1,"text":"a"}""", 5001))));
    }

    [Theory]
    [MemberData(nameof(BadBodies))]
    public async Task A_body_that_breaks_a_rule_is_400_and_stores_nothing(string body)
    {
        await using var h = SaveHarness.Create(db);
        var client = await h.ExtensionAsync();
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");

        using var response = await client.PostAsync("/api/saves", content, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await h.SavesAsync());
    }

    [Fact]
    public async Task A_save_that_is_undone_while_the_page_is_saved_again_is_stored()
    {
        // The delete lands after the insert has found the earlier row and before that row is read.
        var undo = new DeleteBeforeReadingTheSave(db.ConnectionString);
        await using var h = new TokamaWebFactory(
            db.ConnectionString,
            signIn: TestSignIn.Cookie,
            clockStart: TestNames.Now,
            testServices: services => services.ConfigureDbContext<TokamaDbContext>(o => o.AddInterceptors(undo)));
        await using var context = db.NewContext();
        await using var scope = h.Services.CreateAsyncScope();
        var token = await scope.ServiceProvider.GetRequiredService<ExtensionTokens>().CreateAsync(TestAccount.Stamp, Ct);
        Assert.Equal(1, await context.ExtensionTokens
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.ConnectedAt, TestNames.Now), Ct));
        using var client = h.CreateSignInClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        var (first, _) = await SaveHarness.ReadAsync(
            await SaveHarness.PostAsync(client, SaveHarness.Page("https://example.org/race")), HttpStatusCode.Created);

        undo.Armed = true;
        var (second, state) = await SaveHarness.ReadAsync(
            await SaveHarness.PostAsync(client, SaveHarness.Page("https://example.org/race")), HttpStatusCode.Created);

        Assert.False(undo.Armed);
        Assert.Equal("saved", state);
        Assert.NotEqual(first, second);
    }

    private sealed class DeleteBeforeReadingTheSave(string connectionString) : DbCommandInterceptor
    {
        public bool Armed { get; set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (Armed && command.CommandText.StartsWith("SELECT", StringComparison.Ordinal)
                && command.CommandText.Contains("canonical_url", StringComparison.Ordinal))
            {
                Armed = false;
                await using var context = new TestContexts(connectionString).CreateDbContext();
                Assert.Equal(1, await context.Saves.Where(s => s.CanonicalUrl.EndsWith("example.org/race")).ExecuteDeleteAsync(cancellationToken));
            }

            return result;
        }
    }

    [Fact]
    public async Task Undo_deletes_a_save_for_ten_minutes()
    {
        await using var h = SaveHarness.Create(db);
        var client = await h.ExtensionAsync();
        var (early, _) = await SaveHarness.ReadAsync(
            await SaveHarness.PostAsync(client, SaveHarness.Page("https://example.org/early", text: _longText)), HttpStatusCode.Created);
        var (late, _) = await SaveHarness.ReadAsync(
            await SaveHarness.PostAsync(client, SaveHarness.Page("https://example.org/late", text: _longText)), HttpStatusCode.Created);

        var (edge, _) = await SaveHarness.ReadAsync(
            await SaveHarness.PostAsync(client, SaveHarness.Page("https://example.org/edge")), HttpStatusCode.Created);

        h.Factory.Clock.Advance(TimeSpan.FromMinutes(5));
        using var own = await client.DeleteAsync($"/api/saves/{early}", Ct);
        using var again = await client.DeleteAsync($"/api/saves/{early}", Ct);
        h.Factory.Clock.Advance(TimeSpan.FromMinutes(5));
        using var atTheLimit = await client.DeleteAsync($"/api/saves/{edge}", Ct);
        h.Factory.Clock.Advance(TimeSpan.FromMilliseconds(1));
        using var tooLate = await client.DeleteAsync($"/api/saves/{late}", Ct);

        Assert.Equal(
            [HttpStatusCode.NoContent, HttpStatusCode.NotFound, HttpStatusCode.NoContent, HttpStatusCode.NotFound],
            [own.StatusCode, again.StatusCode, atTheLimit.StatusCode, tooLate.StatusCode]);
        Assert.Equal(late, Assert.Single(await h.SavesAsync()).Id);
        Assert.Null(await h.TextAsync(early));
        Assert.NotNull(await h.TextAsync(late));
    }
}
