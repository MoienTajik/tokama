using System.Text.Json;
using Microsoft.Playwright;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Saves;

/// <summary>
/// A saved watch page from <c>Fixtures/</c> under YouTube's address, with <c>extension/youtube.js</c> in it. Every
/// request is answered here: nothing reaches YouTube.
/// </summary>
internal sealed class YouTubePage : IAsyncDisposable
{
    public const string Address = "https://www.youtube.com/watch?v=abc123";

    /// <summary>What YouTube does on a click: it opens the panel and fills it a moment later. The close button closes it.</summary>
    private const string _panel =
        """
        (fills) => {
          const panel = document.querySelector('ytd-engagement-panel-section-list-renderer');
          window.clicks = [];
          document.querySelector('ytd-video-description-transcript-section-renderer button')?.addEventListener('click', () => {
            window.clicks.push('open');
            panel.setAttribute('visibility', 'ENGAGEMENT_PANEL_VISIBILITY_EXPANDED');
            if (fills) setTimeout(() => panel.querySelector('#content').replaceChildren(document.getElementById('transcript').content.cloneNode(true)), 300);
          });
          document.querySelector('.subscribe')?.addEventListener('click', () => window.clicks.push('subscribe'));
          document.querySelector('.chapters-close')?.addEventListener('click', () => window.clicks.push('close chapters'));
          panel.querySelector('#visibility-button button').addEventListener('click', () => {
            window.clicks.push('close');
            panel.setAttribute('visibility', 'ENGAGEMENT_PANEL_VISIBILITY_HIDDEN');
          });
        }
        """;

    private readonly IBrowserContext _context;

    private YouTubePage(IBrowserContext context, IPage page)
    {
        _context = context;
        Page = page;
    }

    public IPage Page { get; }

    public static async Task<YouTubePage> OpenAsync(BrowserFixture browser, string fixture, string address = Address, bool fills = true)
    {
        var context = await browser.NewContextAsync();
        await context.RouteAsync("**/*", route => route.FulfillAsync(new RouteFulfillOptions
        {
            Path = ExtensionFiles.Path("../tests/Tokama.Tests/Features/Saves/Fixtures/" + fixture),
            ContentType = "text/html; charset=utf-8",
        }));
        var page = await context.NewPageAsync();
        await page.GotoAsync(address);
        await page.EvaluateAsync(_panel, fills);

        // Twice, as two clicks on Save in one tab do.
        var script = await File.ReadAllTextAsync(ExtensionFiles.Path("youtube.js"));
        await page.EvaluateAsync("source => { (0, eval)(source); (0, eval)(source); }", script);
        return new YouTubePage(context, page);
    }

    public async Task<JsonElement> ReadVideoAsync() =>
        JsonSerializer.Deserialize<JsonElement>(await Page.EvaluateAsync<string>("async () => JSON.stringify(await readVideo())"));

    /// <summary>
    /// What YouTube does on a click on another video: the address changes at once, the page follows later. The panel of
    /// the new video then holds <paramref name="caption"/>.
    /// </summary>
    public Task GoToAsync(string video, string caption, bool pageFollows = true) => Page.EvaluateAsync(
        """
        ([video, caption, follows]) => {
          history.pushState(null, '', '/watch?v=' + video);
          if (!follows) return;
          document.querySelector('ytd-watch-flexy').setAttribute('video-id', video);
          const transcript = document.getElementById('transcript').content;
          transcript.querySelectorAll('transcript-segment-view-model').forEach((segment, i) => {
            if (i) segment.remove(); else segment.querySelector('.ytAttributedStringHost').textContent = caption;
          });
        }
        """,
        new object[] { video, caption, pageFollows });

    public Task<string[]> ClicksAsync() => Page.EvaluateAsync<string[]>("() => window.clicks");

    public ValueTask DisposeAsync() => _context.DisposeAsync();
}
