using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Tokama.Features.Fetching;
using Tokama.Features.Fetching.Pages;

namespace Tokama.Tests.Features.Fetching.Pages;

/// <summary>robots.txt and the own-site rule, both pure.</summary>
public sealed class PageRulesTests
{
    [Theory]
    // Which group counts.
    [InlineData("User-agent: *\nDisallow: /\n\nUser-agent: tokama\nDisallow: /private", "/post", true)]
    [InlineData("User-agent: *\nDisallow: /\n\nUser-agent: Tokama/1.0\nDisallow: /private", "/private/x", false)]
    [InlineData("User-agent: other\nUser-agent: TOKAMA\nDisallow: /a\n\nUser-agent: tokama\nDisallow: /b", "/a", false)]
    [InlineData("User-agent: other\nUser-agent: TOKAMA\nDisallow: /a\n\nUser-agent: tokama\nDisallow: /b", "/b", false)]
    [InlineData("User-agent: other\nDisallow: /", "/post", true)]
    [InlineData("\uFEFFUser-agent: *\nDisallow: /", "/post", false)]
    // The longest rule wins, and Allow wins a tie.
    [InlineData("User-agent: *\nDisallow: /a\nAllow: /a/b", "/a/b/c", true)]
    [InlineData("User-agent: *\nAllow: /a\nDisallow: /a/b", "/a/b/c", false)]
    [InlineData("User-agent: *\nDisallow: /a\nAllow: /a", "/a", true)]
    // Stars, the end mark, and an empty rule.
    [InlineData("User-agent: *\nDisallow: /*.pdf$", "/doc.pdf", false)]
    [InlineData("User-agent: *\nDisallow: /*.pdf$", "/doc.pdf?x=1", true)]
    [InlineData("User-agent: *\nDisallow: /a*b*c", "/a-x-b-y-c-z", false)]
    [InlineData("User-agent: *\nDisallow: /a*b*c", "/a-c-b", true)]
    [InlineData("User-agent: *\nDisallow: *", "/anything", false)]
    [InlineData("User-agent: *\nDisallow:", "/post", true)]
    [InlineData("User-agent: *\nDisallow: /café # not ASCII", "/caf%C3%A9", false)]
    // Both sides in one form: escapes that are not needed or in small letters, spaces and the like, a star as a character. The longest by octets.
    [InlineData("User-agent: *\nDisallow: /%7Euser/%6D%65", "/~user/me", false)]
    [InlineData("User-agent: *\nDisallow: /caf%c3%a9", "/caf%C3%A9", false)]
    [InlineData("User-agent: *\nDisallow: /a b", "/a%20b", false)]
    [InlineData("User-agent: *\nDisallow: /file-%2A.html", "/file-*.html", false)]
    [InlineData("User-agent: *\nDisallow: /{id}|100%/", "/{id}|100%/x", false)]
    [InlineData("User-agent: *\nAllow: /*.html$\nDisallow: /новости", "/новости/x.html", false)]
    [InlineData("<html>not a robots file</html>\n\0\u0001", "/post", true)]
    public void Robots_txt_says_what_may_be_read(string file, string path, bool allowed) =>
        Assert.Equal(allowed, RobotsRules.Parse(Encoding.UTF8.GetBytes(file)).Allows(new Uri("https://blog.example" + path)));

    [Fact]
    public void Short_rules_count_with_what_they_cost_to_keep() =>
        Assert.InRange(RobotsRules.Parse(Encoding.UTF8.GetBytes("User-agent: *\n" + string.Concat(Enumerable.Repeat("Allow: /\n", 2000)))).Size, 300_000, 500_000);

    // One rule of 512 KiB that alternates a Chinese character and a star. Each of its 131,000 parts is a string of 9
    // characters, which keeps 48 bytes or more: 6 MB a file, and 235 MB for 38 hosts if it were counted as written.
    [Fact]
    public void A_file_of_many_small_parts_counts_at_least_what_it_keeps()
    {
        var rules = RobotsRules.Parse(Encoding.UTF8.GetBytes("User-agent: *\nDisallow: /" + string.Concat(Enumerable.Repeat("中*", 131_000))));
        Assert.InRange(rules.Size, 131_000 * 48, 8_000_000);

        var hosts = new PageHosts(TimeProvider.System);
        var kept = Enumerable.Range(1, 3).Select(i => new Uri($"https://h{i}.example/")).ToList();
        kept.ForEach(url => hosts.Keep(url, rules));

        Assert.Equal([false, false, true], kept.Select(url => hosts.Find(url) is not null));
    }

    // The table is cleaned at 10,000 hosts. What still holds for one kind of feeds, or for one feed, must stay.
    [Theory]
    [InlineData("count", true)]
    [InlineData("count", false)]
    [InlineData("429", true)]
    [InlineData("429", false)]
    [InlineData("403", false)]
    public void A_host_keeps_its_counts_and_quiets_when_the_table_is_cleaned(string what, bool own)
    {
        var hosts = new PageHosts(TimeProvider.System);
        var host = new Uri("https://blog.example/");
        var feed = new PageFeed(1, own ? "https://www.blog.example/rss" : "https://other.example/rss");
        Action<Uri, PageFeed> happens = what switch { "429" => (u, f) => hosts.TooMany(u, f, null), "403" => hosts.Refused, _ => hosts.Count };
        for (var i = 0; i < PageHosts.MaxRequests; i++)
        {
            happens(host, feed);
        }

        for (var i = 0; i < 10_000; i++)
        {
            hosts.Count(new Uri($"https://h{i}.example/"), feed);
        }

        Assert.False(hosts.MayAsk(host, feed));
    }

    [Theory]
    [InlineData(null, 1440)]
    [InlineData(-60, 60)]
    [InlineData(0, 60)]
    [InlineData(60, 60)]
    [InlineData(59 * 60, 60)]
    [InlineData(2 * 3600, 120)]
    [InlineData(3 * 86400, 1440)]
    public void The_time_a_429_names_is_held_within_1_and_24_hours(int? retryAfter, int minutes) =>
        Assert.Equal(TimeSpan.FromMinutes(minutes), PageHosts.QuietAfter429(retryAfter is { } s ? TimeSpan.FromSeconds(s) : null));

    [Fact]
    public void A_later_429_starts_a_new_quiet_and_a_longer_one_lengthens_it()
    {
        var clock = new FakeTimeProvider();
        var hosts = new PageHosts(clock);
        var host = new Uri("https://blog.example/");
        var own = new PageFeed(1, "https://blog.example/rss");
        hosts.TooMany(host, own, TimeSpan.Zero);
        clock.Advance(TimeSpan.FromHours(1));

        hosts.TooMany(host, own, TimeSpan.Zero); // a new quiet,
        Assert.False(hosts.MayAsk(host, own));
        hosts.TooMany(host, own, TimeSpan.FromHours(3)); // and a longer one
        clock.Advance(TimeSpan.FromHours(2));
        Assert.False(hosts.MayAsk(host, own));
    }

    [Fact]
    public void More_than_2000_rules_allow_nothing()
    {
        var file = "User-agent: *\n" + string.Concat(Enumerable.Range(0, 2001).Select(i => $"Disallow: /x{i}\n"));

        Assert.False(RobotsRules.Parse(Encoding.UTF8.GetBytes(file)).Allows(new Uri("https://blog.example/post")));
    }

    [Theory]
    [InlineData("https://feeds.example/p", true)] // the feed's host
    [InlineData("https://blog.example/p", true)] // the site's host
    [InlineData("http://WWW.Blog.Example:443/p", true)]
    [InlineData("https://blog.example./p", true)] // a dot at the end is the same host
    [InlineData("https://m.blog.example/p", false)] // a subdomain of either
    [InlineData("https://a.feeds.example/p", false)]
    [InlineData("https://example/p", false)] // the host above
    [InlineData("https://notblog.example/p", false)]
    [InlineData("https://other.example/p", false)]
    public void A_link_is_on_the_own_site_when_its_host_is_the_feeds_or_the_sites(string link, bool own) =>
        Assert.Equal(own, OwnSite.Is(new Uri(link), "https://www.feeds.example/rss", "https://blog.example/"));

    [Fact]
    public void A_host_with_a_dot_at_the_end_shares_the_turn_of_the_host()
    {
        var throttle = new HostThrottle(TimeProvider.System, Options.Create(new FetchingOptions()));

        using var feed = throttle.TryEnter("blog.example.", out _);

        Assert.Null(throttle.TryEnterForPage("blog.example"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not an address")]
    public void Without_a_site_address_only_the_feeds_host_counts(string? site)
    {
        Assert.True(OwnSite.Is(new Uri("https://feeds.example/p"), "https://feeds.example/rss", site));
        Assert.False(OwnSite.Is(new Uri("https://blog.example/p"), "https://feeds.example/rss", site));
    }
}
