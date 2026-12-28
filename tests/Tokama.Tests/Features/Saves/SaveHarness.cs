using System.Linq.Expressions;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Saves;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Saves;

/// <summary>
/// The real web host with the real schemes (no <c>X-Test-Signed-In</c>), and a client that signs in with a token made by
/// <c>ExtensionTokens</c>.
/// </summary>
internal sealed class SaveHarness : IAsyncDisposable
{
    private readonly TestDb _db;

    private SaveHarness(TestDb db, (string Key, string Value)[] settings, Action<IServiceCollection>? services = null)
    {
        _db = db;
        // The real time: the session cookie's jar uses the real clock.
        Factory = new TokamaWebFactory(
            db.ConnectionString,
            settings.ToDictionary(s => s.Key, s => (string?)s.Value),
            TestSignIn.Cookie,
            TestNames.Now,
            testServices: services);
    }

    public TokamaWebFactory Factory { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static SaveHarness Create(TestDb db, params (string Key, string Value)[] settings) => new(db, settings);

    /// <summary>With services that are registered after the app's own, so they win.</summary>
    public static SaveHarness CreateWith(TestDb db, Action<IServiceCollection> services) => new(db, [], services);

    public ValueTask DisposeAsync() => Factory.DisposeAsync();

    public async Task<T> TokensAsync<T>(Func<ExtensionTokens, Task<T>> use)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await use(scope.ServiceProvider.GetRequiredService<ExtensionTokens>());
    }

    /// <summary>A token that an extension has connected with: what every route takes.</summary>
    public async Task<string> CreateTokenAsync()
    {
        var token = await CreateUnusedTokenAsync();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        var now = Factory.Clock.GetUtcNow();
        await using var context = _db.NewContext();
        Assert.Equal(1, await context.ExtensionTokens.Where(t => t.TokenHash == hash)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.ConnectedAt, now), Ct));
        return token;
    }

    /// <summary>The token of the settings page, as a session with the account's present stamp makes it.</summary>
    public async Task<string> CreateUnusedTokenAsync()
    {
        await using var context = _db.NewContext();
        var stamp = await context.Accounts.Select(a => a.SessionStamp).SingleAsync(Ct);
        return Assert.IsType<string>((await TokensAsync(tokens => tokens.CreateAsync(stamp, Ct))).Token);
    }

    /// <summary>A client that sends the token and nothing else, as the extension does.</summary>
    public HttpClient Client(string? token)
    {
        var client = Factory.CreateSignInClient();
        if (token is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client;
    }

    /// <summary>A client with a connected token, as a browser with the extension.</summary>
    public async Task<HttpClient> ExtensionAsync() => Client(await CreateTokenAsync());

    public static Task<HttpResponseMessage> PostAsync(HttpClient client, object body) =>
        client.PostAsJsonAsync("/api/saves", body, Ct);

    public static object Page(string url, string? title = "A title", string? text = null) =>
        new { url, title, kind = "page", text };

    /// <summary>The id and state of an accepted save.</summary>
    public static async Task<(long Id, string State)> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        using (response)
        {
            Assert.Equal(expected, response.StatusCode);
            var reply = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            return (reply.GetProperty("id").GetInt64(), reply.GetProperty("state").GetString()!);
        }
    }

    public async Task<List<Save>> SavesAsync()
    {
        await using var context = _db.NewContext();
        return await context.Saves.AsNoTracking().OrderBy(s => s.Id).ToListAsync(Ct);
    }

    public async Task<SaveText?> TextAsync(long saveId)
    {
        await using var context = _db.NewContext();
        return await context.SaveTexts.AsNoTracking().SingleOrDefaultAsync(t => t.SaveId == saveId, Ct);
    }

    public async Task<long> TokenCountAsync(Expression<Func<ExtensionToken, bool>>? where = null)
    {
        await using var context = _db.NewContext();
        return await context.ExtensionTokens.LongCountAsync(where ?? (t => true), Ct);
    }

    /// <summary>Connects the user's unused tokens, each with a browser's name.</summary>
    public async Task ConnectTokensAsync()
    {
        var now = Factory.Clock.GetUtcNow();
        await using var context = _db.NewContext();
        await context.ExtensionTokens.Where(t => t.ConnectedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.ConnectedAt, now).SetProperty(t => t.Browser, ExtensionBrowser.Brave), Ct);
    }
}
