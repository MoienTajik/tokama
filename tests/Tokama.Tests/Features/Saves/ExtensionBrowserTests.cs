using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Saves;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Saves;

/// <summary>
/// <c>/api/saves/connection</c>: the browser and system that the extension says it is, and a code that removes
/// itself.
/// </summary>
public sealed class ExtensionBrowserTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _path = "/api/saves/connection";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> SayAsync(HttpClient client, string json) =>
        client.PostAsync(_path, new StringContent(json, Encoding.UTF8, "application/json"), Ct);

    [Fact]
    public async Task The_names_become_the_title_of_the_row_and_the_newest_request_wins()
    {
        await using var h = SaveHarness.Create(db);
        var session = await SavesPageKit.ReaderAsync(h);
        using var extension = h.Client(await h.CreateTokenAsync());

        using var said = await SayAsync(extension, """{ "browser": "Microsoft Edge", "system": "macOS" }""");

        Assert.Equal(HttpStatusCode.NoContent, said.StatusCode);
        var html = await SavesPageKit.GetAsync(session, "/settings/extension");
        Assert.Contains("<span class=\"row__title\">Microsoft Edge on macOS</span>", html, StringComparison.Ordinal);
        Assert.Contains("<span>Connected today</span>", html, StringComparison.Ordinal);
        Assert.Contains("<span>No saves yet</span>", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Remove Microsoft Edge on macOS, connected today\"", html, StringComparison.Ordinal);
        var row = Assert.Single(await h.TokensAsync(t => t.ListAsync(Ct)));
        Assert.Null(row.LastUsedAt);

        using var again = await SayAsync(extension, """{ "system": "Chromium OS" }""");

        row = Assert.Single(await h.TokensAsync(t => t.ListAsync(Ct)));
        Assert.Equal((null, ExtensionSystem.ChromeOs), (row.Browser, row.System));
        Assert.Equal(1, await h.TokenCountAsync(t => t.System == ExtensionSystem.ChromeOs && t.Browser == null));
    }

    [Fact]
    public async Task Text_that_is_not_on_the_list_reaches_neither_the_database_nor_the_page()
    {
        await using var h = SaveHarness.Create(db);
        var session = await SavesPageKit.ReaderAsync(h);
        using var extension = h.Client(await h.CreateTokenAsync());

        using var said = await SayAsync(extension, """{ "browser": "<b>Edge</b>", "system": "MACOS-planted", "device": "planted" }""");

        Assert.Equal(HttpStatusCode.NoContent, said.StatusCode);
        Assert.Equal(1, await h.TokenCountAsync(t => t.System == null && t.Browser == null));
        var html = await SavesPageKit.GetAsync(session, "/settings/extension");
        Assert.Contains("<span class=\"row__title\">Connected today</span>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("planted", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Edge", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_the_code_in_the_header_names_its_own_browser()
    {
        await using var h = SaveHarness.Create(db);
        var session = await SavesPageKit.ReaderAsync(h);
        using var mine = h.Client(await h.CreateTokenAsync());
        using var wrong = h.Client("tks_" + new string('x', 43));
        const string body = """{ "browser": "Brave", "system": "Linux" }""";

        using var unknown = await SayAsync(wrong, body);
        using var cookie = await SayAsync(session, body);
        using var array = await SayAsync(mine, "[1]");
        using var number = await SayAsync(mine, """{ "browser": 5 }""");

        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, cookie.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, array.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, number.StatusCode);
        Assert.Equal(1, await h.TokenCountAsync(t => t.Browser == null));
        using var accepted = await SayAsync(mine, body);
        Assert.Equal(1, await h.TokenCountAsync(t => t.Browser == ExtensionBrowser.Brave && t.System == ExtensionSystem.Linux));
    }

    [Fact]
    public async Task A_code_removes_its_own_row_and_no_other()
    {
        await using var h = SaveHarness.Create(db);
        var session = await SavesPageKit.ReaderAsync(h);
        var mine = await h.CreateTokenAsync();
        using var extension = h.Client(mine);
        using var said = await SayAsync(extension, """{ "browser": "Brave" }""");
        var sibling = await h.CreateTokenAsync();

        using var cookie = await session.DeleteAsync(_path, Ct);
        using var removed = await extension.DeleteAsync(_path, Ct);
        using var again = await extension.DeleteAsync(_path, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, cookie.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, again.StatusCode);
        Assert.Equal(1, await h.TokenCountAsync());
        using var stillGood = h.Client(sibling);
        using var named = await SayAsync(stillGood, "{}");
        Assert.Equal(HttpStatusCode.NoContent, named.StatusCode);
    }

    // Over Kestrel: the test server does not enforce a body limit.
    [Fact]
    public async Task A_body_over_1_KB_is_413()
    {
        await using var h = SaveHarness.Create(db);
        h.Factory.UseKestrel(0);
        h.Factory.StartServer();
        var token = await h.CreateTokenAsync();
        var address = h.Factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient(new SocketsHttpHandler()) { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var request = new HttpRequestMessage(HttpMethod.Post, _path)
        {
            Content = new StringContent($$"""{ "browser": "Brave", "system": "{{new string('a', 1024)}}" }""", Encoding.UTF8, "application/json"),
        };
        request.Headers.ExpectContinue = true;

        using var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(1, await h.TokenCountAsync(t => t.Browser == null));
    }

    [Theory]
    [InlineData("Microsoft Edge", "macOS", "Microsoft Edge on macOS")]
    [InlineData("Google Chrome", "Windows", "Chrome on Windows")]
    [InlineData("Brave", "Linux", "Brave on Linux")]
    [InlineData("Opera", "Chrome OS", "Opera on ChromeOS")]
    [InlineData("Vivaldi", "Chromium OS", "Vivaldi on ChromeOS")]
    [InlineData("Chromium", null, "Chromium")]
    [InlineData(null, "macOS", "A browser on macOS")]
    [InlineData("google chrome", "macos", null)]
    [InlineData("Microsoft Edge ", "", null)]
    public void Only_the_exact_names_of_the_list_are_shown(string? browser, string? system, string? title) =>
        Assert.Equal(title, BrowserNames.Title(BrowserNames.Browser(browser), BrowserNames.System(system)));
}
