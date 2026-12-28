using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;
using static Microsoft.Playwright.Assertions;

namespace Tokama.Tests.Features.Saves;

/// <summary>
/// The extension against the real web host and its database, with a real token: what <c>extract.js</c> reads from a
/// page, sent by the popup.
/// </summary>
public sealed class ExtensionHostTests(TestDb db, BrowserFixture browser) : IClassFixture<TestDb>, IClassFixture<BrowserFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_saved_article_is_stored_and_Undo_removes_it()
    {
        var sentence = "The heat pump ran all winter, and the bill was lower than the gas bill of the year before. ";
        var article = await ExtractAsync(
            $"<title>A year of heat</title><nav>Visit our shop</nav><article><h1>Heat</h1><p>{string.Concat(Enumerable.Repeat(sentence, 12))}</p></article>");
        await using var h = SaveHarness.Create(db);
        using var host = h.Client(token: null);
        await using var popup = await ExtensionPage.OpenAsync(browser, "popup.html", await h.CreateTokenAsync(), article);
        popup.Host = host;

        await popup.PressAsync("Save this page");

        await Expect(popup.Page.Locator("#view .notice__title")).ToHaveTextAsync("Saved");
        var save = Assert.Single(await h.SavesAsync());
        Assert.Equal((SaveKind.Page, "A year of heat", false), (save.Kind, save.Title, save.Truncated));
        Assert.EndsWith("/page", save.Url, StringComparison.Ordinal);
        var stored = (await h.TextAsync(save.Id))!.Text;
        Assert.Contains("The heat pump ran all winter", stored, StringComparison.Ordinal);
        Assert.DoesNotContain("Visit our shop", stored, StringComparison.Ordinal);

        await popup.PressAsync("Undo");

        await Expect(popup.Page.Locator("#view .notice__title")).ToHaveTextAsync("Removed");
        Assert.Empty(await h.SavesAsync());
    }

    [Fact]
    public async Task A_saved_video_is_stored_as_its_transcript_with_the_seconds()
    {
        JsonElement video;
        await using (var youtube = await YouTubePage.OpenAsync(browser, "youtube-watch.html"))
        {
            video = await youtube.ReadVideoAsync();
        }

        await using var h = SaveHarness.Create(db);
        using var host = h.Client(token: null);
        await using var popup = await ExtensionPage.OpenAsync(browser, "popup.html", await h.CreateTokenAsync(), video);
        popup.Host = host;

        await popup.PressAsync("Save this page");

        await Expect(popup.Page.Locator("#view .notice__title")).ToHaveTextAsync("Saved");
        var save = Assert.Single(await h.SavesAsync());
        // 1:02:03 is the last second, so 63 minutes.
        Assert.Equal((SaveKind.Video, "Insulating an old house", (short)63), (save.Kind, save.Title, save.ReadMinutes));
        var stored = (await h.TextAsync(save.Id))!;
        var segments = video.GetProperty("segments").EnumerateArray().Select(s => s.GetProperty("text").GetString()!).ToList();
        Assert.Equal(string.Join(' ', segments), stored.Text);
        var offsets = JsonSerializer.Deserialize<int[][]>(stored.Segments!)!;
        Assert.Equal([12, 725, 3723], offsets.Select(o => o[1]));
        Assert.Equal([0, segments[0].Length + 1, segments[0].Length + segments[1].Length + 2], offsets.Select(o => o[0]));
    }

    [Fact]
    public async Task The_text_of_the_settings_page_connects_and_the_row_removed_there_ends_it()
    {
        const string page = "/settings/extension";
        await using var h = SaveHarness.Create(db);
        var session = await SavesPageKit.ReaderAsync(h);
        using var made = await SignInTestClient.PostFormAsync(session, page + "?handler=connect", await SavesPageKit.GetAsync(session, page));
        var text = Regex.Match(await made.Content.ReadAsStringAsync(Ct), "value=\"[^\"]*#(tks_[A-Za-z0-9_-]{43})\" data-connection-text");
        Assert.True(text.Success);
        using var host = h.Client(token: null);
        await using var options = await ExtensionPage.OpenAsync(browser, "options.html", code: null);
        options.Host = host;

        // As the page's script writes it: the address the browser reached the page at.
        await options.Page.GetByLabel("Connection text").FillAsync($"{ExtensionPage.Address}/#{text.Groups[1].Value}");
        await options.Page.GetByRole(AriaRole.Button, new() { Name = "Connect" }).ClickAsync();
        await Expect(options.Page.GetByText("This browser is connected to your Tokama")).ToBeVisibleAsync();
        var code = await options.StoredCodeAsync();
        Assert.NotEqual(text.Groups[1].Value, code);

        var article = new { url = "https://example.org/a", title = "A title", text = new string('a', 300) };
        await using var popup = await ExtensionPage.OpenAsync(browser, "popup.html", code, article);
        popup.Host = host;
        await popup.PressAsync("Save this page");
        await Expect(popup.Page.Locator("#view .notice__title")).ToHaveTextAsync("Saved");
        await popup.PressAsync("Undo");
        await Expect(popup.Page.Locator("#view .notice__title")).ToHaveTextAsync("Removed");
        Assert.Empty(await h.SavesAsync());

        var row = Assert.Single(await h.TokensAsync(t => t.ListAsync(Ct)));
        Assert.Equal(ExtensionBrowser.Edge, row.Browser);
        using var removed = await SignInTestClient.PostFormAsync(
            session, page + "?handler=remove", await SavesPageKit.GetAsync(session, page),
            ("browserId", row.Id.ToString(CultureInfo.InvariantCulture)));
        await popup.PressAsync("Save this page");

        await Expect(popup.Page.Locator("#view .notice__title")).ToHaveTextAsync("This browser isn’t connected any more");
        Assert.Null(await popup.StoredCodeAsync());
        Assert.Empty(await h.SavesAsync());
    }

    private async Task<JsonElement> ExtractAsync(string html)
    {
        await using var server = await LocalHttpServer.StartAsync(
            app => app.MapGet("/page", () => Results.Content("<!doctype html><meta charset=utf-8>" + html, "text/html; charset=utf-8")));
        await using var context = await browser.NewContextAsync();
        var page = await context.NewPageAsync();
        await page.GotoAsync(server.Url("page").ToString());
        foreach (var script in new[] { "vendor/Readability.js", "extract.js" })
        {
            await page.EvaluateAsync("source => { (0, eval)(source); }", await File.ReadAllTextAsync(ExtensionFiles.Path(script)));
        }

        return JsonSerializer.Deserialize<JsonElement>(await page.EvaluateAsync<string>("() => JSON.stringify(extract())"));
    }
}
