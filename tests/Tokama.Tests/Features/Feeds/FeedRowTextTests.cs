using Tokama.Features.Feeds;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Feeds;

namespace Tokama.Tests.Features.Feeds;

public sealed class FeedRowTextTests
{
    // Monday 2026-12-21 12:00 UTC
    private static readonly DateTimeOffset _now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private static FeedRow Row(
        DateTimeOffset? newest = null, DateTimeOffset? fetched = null, FeedStatus status = FeedStatus.Active, string? kind = null,
        int errors = 0, string? title = null, string? site = null, string url = "https://feed.example/rss") =>
        new(1, url, title, site, status, kind, errors, fetched, newest, _now.AddDays(-60), 0, null, 0, 0);

    [Theory]
    [InlineData(30, "Newest post 1 min ago")]
    [InlineData(2 * 3600, "Newest post 2 h ago")]
    [InlineData(26 * 3600, "Newest post yesterday")]
    [InlineData(3 * 86400, "Newest post 3 days ago")]
    [InlineData(8 * 86400, "Newest post 13 December")]
    [InlineData(40 * 86400, "No new posts since 11 November")]
    [InlineData(-3600, "Newest post 1 min ago")]
    public void A_working_row_says_when_the_newest_post_came(int secondsAgo, string expected) =>
        Assert.Equal(expected, FeedRowText.WorkingText(Row(newest: _now.AddSeconds(-secondsAgo), fetched: _now), _now));

    [Fact]
    public void A_post_from_an_earlier_year_names_the_year() =>
        Assert.Equal(
            "No new posts since 3 September 2025",
            FeedRowText.WorkingText(Row(newest: new DateTimeOffset(2025, 9, 3, 8, 0, 0, TimeSpan.Zero), fetched: _now), _now));

    [Fact]
    public void A_fetched_feed_with_no_items_and_a_feed_not_yet_read_say_so()
    {
        Assert.Equal("No new posts in the last 2 months", FeedRowText.WorkingText(Row(fetched: _now), _now));
        Assert.Equal(FeedRowText.FirstReadText, FeedRowText.WorkingText(Row(), _now));
    }

    [Theory]
    [InlineData("timeout", "Not updating", "The site hasn’t answered since 18 December. Tokama keeps trying. Remove the feed if the site has closed.")]
    [InlineData("network", "Not updating", "The site hasn’t answered since 18 December. Tokama keeps trying. Remove the feed if the site has closed.")]
    [InlineData("internal", "Not updating", "The site hasn’t answered since 18 December. Tokama keeps trying. Remove the feed if the site has closed.")]
    [InlineData("http_503", "Not updating", "The site hasn’t answered since 18 December. Tokama keeps trying. Remove the feed if the site has closed.")]
    [InlineData("http_408", "Not updating", "The site hasn’t answered since 18 December. Tokama keeps trying. Remove the feed if the site has closed.")]
    [InlineData("http_429", "Not updating", "The site hasn’t answered since 18 December. Tokama keeps trying. Remove the feed if the site has closed.")]
    [InlineData(null, "Not updating", "The site hasn’t answered since 18 December. Tokama keeps trying. Remove the feed if the site has closed.")]
    [InlineData("weird", "Not updating", "The site hasn’t answered since 18 December. Tokama keeps trying. Remove the feed if the site has closed.")]
    [InlineData("http_404", "Can’t read", "Tokama hasn’t been able to read a feed at this address since 18 December. Remove it, then try adding the site’s home page: Tokama looks for a feed there.")]
    [InlineData("http_400", "Can’t read", "Tokama hasn’t been able to read a feed at this address since 18 December. Remove it, then try adding the site’s home page: Tokama looks for a feed there.")]
    [InlineData("http_401", "Can’t read", "Tokama hasn’t been able to read a feed at this address since 18 December. Remove it, then try adding the site’s home page: Tokama looks for a feed there.")]
    [InlineData("http_403", "Can’t read", "Tokama hasn’t been able to read a feed at this address since 18 December. Remove it, then try adding the site’s home page: Tokama looks for a feed there.")]
    [InlineData("http_abc", "Can’t read", "Tokama hasn’t been able to read a feed at this address since 18 December. Remove it, then try adding the site’s home page: Tokama looks for a feed there.")]
    [InlineData("parse", "Can’t read", "Tokama hasn’t been able to read a feed at this address since 18 December. Remove it, then try adding the site’s home page: Tokama looks for a feed there.")]
    [InlineData("blocked", "Can’t read", "Tokama hasn’t been able to read a feed at this address since 18 December. Remove it, then try adding the site’s home page: Tokama looks for a feed there.")]
    [InlineData("invalid_url", "Can’t read", "Tokama hasn’t been able to read a feed at this address since 18 December. Remove it, then try adding the site’s home page: Tokama looks for a feed there.")]
    [InlineData("too_many_redirects", "Can’t read", "Tokama hasn’t been able to read a feed at this address since 18 December. Remove it, then try adding the site’s home page: Tokama looks for a feed there.")]
    [InlineData("too_large", "Too large", "This feed has been too large for Tokama to read since 18 December. Remove it, then add a smaller feed from the same site if it has one.")]
    public void A_failing_row_says_what_the_reader_can_do(string? kind, string chip, string expected)
    {
        var row = Row(fetched: new DateTimeOffset(2026, 12, 18, 6, 0, 0, TimeSpan.Zero), status: FeedStatus.Failing, kind: kind, errors: 10);

        Assert.True(FeedRowText.IsProblem(row));
        Assert.Equal(chip, FeedRowText.Chip(row));
        Assert.Equal(expected, FeedRowText.ProblemText(row, _now));
    }

    [Theory]
    [InlineData("timeout", "Not updating", "The site hasn’t answered yet. Nothing to do: Tokama keeps trying.")]
    [InlineData("http_404", "Can’t read", "Tokama can’t read a feed at this address. Remove it, then try adding the site’s home page: Tokama looks for a feed there.")]
    [InlineData("http_403", "Can’t read", "Tokama can’t read a feed at this address. Remove it, then try adding the site’s home page: Tokama looks for a feed there.")]
    [InlineData("too_large", "Too large", "This feed is too large for Tokama to read. Remove it, then add a smaller feed from the same site if it has one.")]
    public void A_feed_never_read_that_has_failed_is_a_problem_row(string kind, string chip, string expected)
    {
        var row = Row(kind: kind, errors: 2);

        Assert.True(FeedRowText.IsProblem(row));
        Assert.Equal(chip, FeedRowText.Chip(row));
        Assert.Equal(expected, FeedRowText.ProblemText(row, _now));
        Assert.False(FeedRowText.IsProblem(Row()));
    }

    /// <summary>A working feed that posted an hour ago and that Tokama has known for <paramref name="knownDays"/>.</summary>
    private static FeedRow Counted(int posts = 0, double knownDays = 30, int ranked = 0, int picked = 0, string title = "A feed", long id = 1) =>
        Row(newest: _now.AddHours(-1), fetched: _now, title: title) with
        {
            Id = id,
            CreatedAt = _now.AddDays(-knownDays),
            Posts = posts,
            Ranked = ranked,
            Picked = picked,
        };

    [Theory]
    [InlineData(30, 30, "About 1 post a day")]
    [InlineData(29, 30, "About 7 posts a week")]
    [InlineData(5, 30, "About 1 post a week")]
    [InlineData(4, 30, "About 4 posts a month")]
    [InlineData(1, 30, "About 1 post a month")]
    [InlineData(120, 30, "About 4 posts a day")]
    [InlineData(5, 3, "About 2 posts a day")]
    [InlineData(1, 7, "About 1 post a week")]
    [InlineData(3, 2.9, null)]
    [InlineData(4, 3, null)] // too few days and too few posts
    [InlineData(0, 30, null)]
    public void The_pace_is_said_once_enough_is_known(int posts, double knownDays, string? expected)
    {
        var rate = FeedRowText.PostsPerDay(Counted(posts, knownDays), _now);

        Assert.Equal(expected, rate is { } r ? FeedRowText.RateText(r) : null);
    }

    [Fact]
    public void A_problem_row_shows_no_pace()
    {
        var row = Counted(posts: 90) with { Status = FeedStatus.Failing };

        Assert.Null(FeedRowText.PostsPerDay(row, _now));
    }

    [Fact]
    public void Old_posts_count_as_days_Tokama_knows_the_feed_by()
    {
        var added = Counted(posts: 1, knownDays: 0) with { OldestPostAt = _now.AddDays(-400) };

        Assert.Equal("About 1 post a month", FeedRowText.RateText(FeedRowText.PostsPerDay(added, _now)!.Value));
    }

    [Theory]
    [InlineData(4 * 24, "About 100 posts a day")] // the rows read cover the last 4 days
    [InlineData(60 * 24 - 1, "About 13 posts a day")] // they still reach back to the first day: the old rule
    public void At_the_limit_the_pace_is_over_the_time_the_rows_read_cover(int cutHoursAgo, string expected)
    {
        var row = Counted(posts: 400, knownDays: 60) with { OldestPostAt = _now.AddDays(-40), CutAt = _now.AddHours(-cutHoursAgo) };

        Assert.Equal(expected, FeedRowText.RateText(FeedRowText.PostsPerDay(row, _now)!.Value));
    }

    [Theory]
    [InlineData(14, 3, "3 of 14 articles picked", false)]
    [InlineData(6, 0, "0 of 6 articles picked", false)]
    [InlineData(1, 1, "1 of 1 article picked", false)]
    [InlineData(2, 5, "2 of 2 articles picked", false)]
    [InlineData(0, 0, null, false)]
    [InlineData(19, 0, "0 of 19 articles picked", false)]
    [InlineData(20, 1, "1 of 20 articles picked", false)]
    [InlineData(20, 0, null, true)] // the chip says it
    public void Picks_are_said_in_words_or_by_the_chip(int ranked, int picked, string? text, bool chip)
    {
        var row = Counted(ranked: ranked, picked: picked);

        Assert.Equal((text, chip), (FeedRowText.PicksText(row, _now), FeedRowText.NothingPicked(row, _now)));
    }

    [Theory]
    [InlineData(30)]
    [InlineData(null)]
    public void A_silent_feed_says_nothing_of_picks(int? daysSincePost)
    {
        var row = Counted(ranked: 25) with { NewestPostAt = daysSincePost is { } days ? _now.AddDays(-days) : null };

        Assert.Equal((null, false), (FeedRowText.PicksText(row, _now), FeedRowText.NothingPicked(row, _now)));
    }

    [Fact]
    public void Busiest_first_keeps_problems_on_top_and_rows_without_a_rate_at_the_end()
    {
        FeedRow[] rows =
        [
            Counted(title: "B no rate", id: 1),
            Counted(posts: 3, title: "Slow", id: 2),
            Counted(posts: 90, title: "Busy", id: 3),
            Counted(posts: 3, title: "Also slow", id: 4),
            Counted(title: "A no rate", id: 5),
            Counted(posts: 200, title: "Broken", id: 6) with { Status = FeedStatus.Failing },
        ];

        Assert.Equal([6, 3, 4, 2, 5, 1], FeedRowText.Sort(rows, _now).Select(r => r.Id));
        Assert.Equal([6, 5, 4, 1, 3, 2], FeedRowText.Sort(rows).Select(r => r.Id));
    }

    [Fact]
    public void A_gone_row_has_its_own_chip_and_sentence()
    {
        var row = Row(fetched: _now.AddDays(-30), status: FeedStatus.Gone, kind: "http_410", errors: 20);

        Assert.True(FeedRowText.IsProblem(row));
        Assert.Equal("Gone", FeedRowText.Chip(row));
        Assert.Equal(FeedRowText.GoneText, FeedRowText.ProblemText(row, _now));
    }

    [Theory]
    [InlineData(0, 200, "0")]
    [InlineData(179, 200, "179")]
    [InlineData(180, 200, "180 of 200")]
    [InlineData(200, 200, "200 of 200")]
    [InlineData(2, 3, "2 of 3")]
    public void The_count_shows_the_cap_from_nine_tenths_up(int count, int max, string expected) =>
        Assert.Equal(expected, FeedRowText.CountText(count, max));

    [Theory]
    [InlineData("A title", "https://site.example/", "https://feed.example/rss", "A title")]
    [InlineData(null, "https://site.example/blog", "https://feed.example/rss", "site.example")]
    [InlineData(null, null, "https://feed.example/rss", "feed.example/rss")]
    [InlineData("  ", "javascript:alert(1)", "https://feed.example/rss", "feed.example/rss")]
    [InlineData(null, null, "https://feeds.feedburner.com/TechCrunch", "feeds.feedburner.com/TechCrunch")]
    [InlineData(null, null, "https://example.com/", "example.com")]
    [InlineData(null, null, "https://example.com/feed?cat=7", "example.com/feed?cat=7")]
    public void The_title_falls_back_to_the_site_then_the_feed_address(string? title, string? site, string url, string expected) =>
        Assert.Equal(expected, FeedTitle.Display(title, site, url));

    [Fact]
    public void A_long_address_name_keeps_its_start_and_its_end()
    {
        // Varied characters, so a wrong head or tail cannot match.
        var name = "example.com/" + string.Concat(Enumerable.Range(10, 44)).PadRight(88, 'x');
        Assert.Equal(100, name.Length);

        var shown = FeedTitle.Display(null, null, $"https://{name}");

        Assert.Equal(name[..48] + "…" + name[^28..], shown);
        Assert.Equal(77, shown.Length);
    }

    [Fact]
    public void Problem_rows_come_first_then_titles_in_order()
    {
        var rows = new[]
        {
            Row(title: "b feed", fetched: _now),
            Row(title: "Zed", status: FeedStatus.Failing, fetched: _now),
            Row(title: "A feed", fetched: _now),
            Row(title: "Alpha", status: FeedStatus.Gone),
        };

        Assert.Equal(["Alpha", "Zed", "A feed", "b feed"], FeedRowText.Sort(rows).Select(FeedRowText.DisplayTitle));
    }
}
