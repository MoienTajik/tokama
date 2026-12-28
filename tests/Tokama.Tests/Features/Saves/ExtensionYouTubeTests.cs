using System.Text.Json;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Saves;

/// <summary>What <c>extension/youtube.js</c> takes from a watch page, in a real browser.</summary>
public sealed class ExtensionYouTubeTests(BrowserFixture browser) : IClassFixture<BrowserFixture>
{
    private static List<(int T, string Text)> Segments(JsonElement video) =>
        [.. video.GetProperty("segments").EnumerateArray().Select(s => (s.GetProperty("t").GetInt32(), s.GetProperty("text").GetString()!))];

    [Fact]
    public async Task The_panel_is_opened_read_with_the_seconds_and_closed_again()
    {
        // An address as a click in a playlist or a search result leaves it.
        await using var youtube = await YouTubePage.OpenAsync(
            browser, "youtube-watch.html", YouTubePage.Address + "&list=PL1&index=2&t=30s&pp=ygUEd2FsbA%3D%3D");

        var video = await youtube.ReadVideoAsync();

        Assert.Equal(YouTubePage.Address, video.GetProperty("url").GetString());
        Assert.Equal("Insulating an old house", video.GetProperty("title").GetString());
        var segments = Segments(video);
        Assert.Equal([12, 725, 3723], segments.Select(s => s.T));
        // The two short lines are one span; the screen reader's label of the time is in none.
        Assert.Equal(
            "Today we open the wall behind the radiator and look at what is in it. There is nothing in it, which is why the room is cold.",
            segments[0].Text);
        Assert.StartsWith("A year later", segments[^1].Text, StringComparison.Ordinal);
        // Its own panel, not the one that the reader had open.
        Assert.Equal(["open", "close"], await youtube.ClicksAsync());

        // A second Save reads what is there already.
        Assert.Equal(segments, Segments(await youtube.ReadVideoAsync()));
        Assert.Equal(["open", "close"], await youtube.ClicksAsync());
    }

    [Fact]
    public async Task The_next_video_is_not_given_the_transcript_that_the_panel_kept()
    {
        await using var youtube = await YouTubePage.OpenAsync(browser, "youtube-watch.html");
        await youtube.ReadVideoAsync();
        await youtube.GoToAsync("next456", "The next video is about the roof.");

        var video = await youtube.ReadVideoAsync();

        Assert.Equal("https://www.youtube.com/watch?v=next456", video.GetProperty("url").GetString());
        Assert.Equal([(12, "The next video is about the roof.")], Segments(video));
        Assert.Equal(["open", "close", "open", "close"], await youtube.ClicksAsync());
    }

    [Theory]
    [InlineData(false)] // the address moved before the read, and the page had not followed
    [InlineData(true)] // the address moved during the read
    public async Task A_page_on_its_way_to_another_video_gives_no_transcript(bool duringTheRead)
    {
        await using var youtube = await YouTubePage.OpenAsync(browser, "youtube-watch.html");
        await youtube.Page.Clock.InstallAsync();
        if (!duringTheRead)
        {
            await youtube.GoToAsync("next456", "", pageFollows: false);
        }

        var reading = youtube.ReadVideoAsync();
        await youtube.Page.Clock.RunForAsync(100);
        if (duringTheRead)
        {
            await youtube.GoToAsync("next456", "", pageFollows: false);
        }

        await youtube.Page.Clock.RunForAsync(5_000);

        var video = await reading;
        Assert.True(video.GetProperty("changed").GetBoolean());
        Assert.False(video.TryGetProperty("segments", out _));
    }

    [Fact]
    public async Task A_panel_that_opens_late_is_closed_too()
    {
        await using var youtube = await YouTubePage.OpenAsync(browser, "youtube-watch.html", fills: false);
        await youtube.Page.EvaluateAsync(
            """
            () => {
              const button = document.querySelector('ytd-video-description-transcript-section-renderer button');
              const slow = button.cloneNode(true); // without the fixture's own listener
              button.replaceWith(slow);
              const panel = document.querySelector('ytd-engagement-panel-section-list-renderer');
              slow.addEventListener('click', () => setTimeout(() => panel.setAttribute('visibility', 'ENGAGEMENT_PANEL_VISIBILITY_EXPANDED'), 5000));
            }
            """);
        await youtube.Page.Clock.InstallAsync();
        var reading = youtube.ReadVideoAsync();

        await youtube.Page.Clock.RunForAsync(8_000);

        Assert.Empty(Segments(await reading));
        Assert.Equal(["close"], await youtube.ClicksAsync());
    }

    [Fact]
    public async Task No_more_segments_are_sent_than_the_server_takes()
    {
        await using var youtube = await YouTubePage.OpenAsync(browser, "youtube-watch.html");
        // 5,001 lines, each too long to be merged with the next.
        await youtube.Page.EvaluateAsync(
            """
            () => {
              const content = document.querySelector('#content');
              const line = document.getElementById('transcript').content.querySelector('transcript-segment-view-model');
              line.querySelector('.ytAttributedStringHost').textContent = 'x'.repeat(200);
              for (let i = 0; i < 5001; i++) content.append(line.cloneNode(true));
            }
            """);

        Assert.Equal(5000, Segments(await youtube.ReadVideoAsync()).Count);
    }

    [Fact]
    public async Task A_panel_that_the_reader_opened_stays_open_and_the_older_markup_is_read()
    {
        await using var youtube = await YouTubePage.OpenAsync(browser, "youtube-watch-older.html");

        var video = await youtube.ReadVideoAsync();

        Assert.Equal("Sharpening a chisel", video.GetProperty("title").GetString());
        Assert.Equal([(5, "Flatten the back first.")], Segments(video));
        Assert.Empty(await youtube.ClicksAsync());
    }

    [Fact]
    public async Task A_video_without_a_transcript_button_has_no_segments_and_nothing_is_clicked()
    {
        await using var youtube = await YouTubePage.OpenAsync(browser, "youtube-watch-none.html");

        Assert.Empty(Segments(await youtube.ReadVideoAsync()));
        Assert.Empty(await youtube.ClicksAsync());
    }

    [Fact]
    public async Task A_panel_that_stays_empty_is_given_up_after_4_seconds_and_closed()
    {
        await using var youtube = await YouTubePage.OpenAsync(browser, "youtube-watch.html", fills: false);
        await youtube.Page.Clock.InstallAsync();
        var reading = youtube.ReadVideoAsync();

        // Not before: the panel may still be loading.
        await youtube.Page.Clock.RunForAsync(3_500);
        Assert.Equal(["open"], await youtube.ClicksAsync());
        await youtube.Page.Clock.RunForAsync(1_000);

        Assert.Empty(Segments(await reading));
        Assert.Equal(["open", "close"], await youtube.ClicksAsync());
    }

    [Fact]
    public async Task Another_page_of_YouTube_is_not_read()
    {
        await using var youtube = await YouTubePage.OpenAsync(browser, "youtube-watch.html", "https://www.youtube.com/results?search_query=wall");

        Assert.Equal(JsonValueKind.Null, (await youtube.ReadVideoAsync()).ValueKind);
        Assert.Empty(await youtube.ClicksAsync());
    }
}
