using System.Net;
using System.Text;
using System.Text.Json;
using Tokama.Shared.SafeHttp;

namespace Tokama.Tests.Features.Tags;

/// <summary>What the feed check fetches and says, with answers made up here.</summary>
public sealed class StarterFeedCheckTests
{
    private const string _feed = "<rss version=\"2.0\"><channel><title>t</title></channel></rss>";

    private readonly List<string> _lines = [];
    private readonly List<string> _fetched = [];

    [Fact]
    public async Task Each_address_gets_one_word_and_each_word_one_sentence()
    {
        string[] names = ["ok", "moved", "not-a-feed", "too-large", "refused", "gone", "redirects", "broken"];
        string[] words = ["ok", "moved", "not-a-feed", "too-large", "refused", "error", "error", "error"];

        var passed = await RunAsync(File(names.Select(Url)), null, url => Task.FromResult(url.Host.Split('.')[0] switch
        {
            "moved" => Answer(url, _feed) with { PermanentUrl = new Uri(Url("elsewhere")) },
            "not-a-feed" => Answer(url, "<html>secret text of the server</html>"),
            "too-large" => Failed(url, SafeHttpError.TooLarge),
            "refused" => Failed(url, SafeHttpError.Blocked),
            "gone" => Answer(url, _feed) with { StatusCode = HttpStatusCode.Gone },
            "redirects" => Failed(url, SafeHttpError.TooManyRedirects),
            "broken" => throw new InvalidOperationException("secret text of an exception"),
            _ => Answer(url, _feed),
        }));

        Assert.False(passed);
        Assert.Equal([.. words.Zip(names, (word, name) => $"{word} {Url(name)}"), "8 feeds checked."], _lines.Take(9));
        Assert.Equal(
            ["moved:", "not-a-feed:", "refused:", "too-large:", "error:"], _lines.Skip(9).Select(l => l.Split(' ')[0]));
        Assert.DoesNotContain(_lines, l => l.Contains("secret text", StringComparison.Ordinal));
        Assert.Equal(names.Length, _fetched.Count);
    }

    [Theory]
    [InlineData(null, SafeHttpError.Timeout, "no-answer", 2)]
    [InlineData(null, SafeHttpError.Network, "no-answer", 2)]
    [InlineData(429, null, "no-answer", 2)]
    [InlineData(503, null, "no-answer", 2)]
    [InlineData(403, null, "no-answer", 1)]
    [InlineData(404, null, "error", 1)]
    [InlineData(410, null, "error", 1)]
    public async Task No_answer_fails_a_pull_request_but_not_the_check_of_all_feeds(
        int? status, SafeHttpError? error, string word, int tries)
    {
        Task<SafeResponse> Down(Uri url) => Task.FromResult(
            error is { } e ? Failed(url, e) : Answer(url, _feed) with { StatusCode = (HttpStatusCode)status!.Value });

        var all = await RunAsync(File([Url("a")]), null, Down);

        Assert.Equal(word == "no-answer", all);
        Assert.Equal(tries, _fetched.Count);
        Assert.Equal($"{word} {Url("a")}", _lines[0]);
        Assert.StartsWith(word + ": ", _lines[^1], StringComparison.Ordinal);
        Assert.False(await RunAsync(File([Url("a")]), File([]), Down));
    }

    [Fact]
    public async Task A_feed_that_answers_the_second_time_is_ok_and_its_address_is_written_as_fetched()
    {
        var calls = 0;

        // The first letter after "ex" is a Cyrillic one.
        var passed = await RunAsync(File(["https://ex\u0430mple.org/feed"]), File([]), url => Task.FromResult(
            ++calls == 1 ? Failed(url, SafeHttpError.Network) : Answer(url, _feed)));

        Assert.True(passed);
        Assert.StartsWith("ok https://xn--", _lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_addresses_that_are_new_are_fetched_and_at_most_30_of_them()
    {
        var older = File([Url("a")]);

        Assert.True(await RunAsync(File(["https://A.example:443/feed", Url("b")]), older, url => Task.FromResult(Answer(url, _feed))));
        Assert.Equal([Url("b")], _fetched);

        _fetched.Clear();
        var many = File(Enumerable.Range(1, 31).Select(i => Url($"n{i}")));
        Assert.False(await RunAsync(many, older, url => Task.FromResult(Answer(url, _feed))));
        Assert.Empty(_fetched);
        Assert.StartsWith("Please split this pull request", _lines[^1], StringComparison.Ordinal);

        // The weekly run has no older file and no limit.
        Assert.True(await RunAsync(many, null, url => Task.FromResult(Answer(url, _feed))));
        Assert.Equal(31, _fetched.Count);
    }

    [Theory]
    [InlineData("http://b.example/feed")]
    [InlineData("https://127.0.0.1/feed")]
    [InlineData("https://localhost/feed")]
    [InlineData("https://b.example/feed?token=1")]
    public async Task A_file_that_breaks_a_rule_is_not_fetched_at_all_and_no_redirect_may_break_one(string address)
    {
        var passed = await RunAsync(File([Url("a"), address]), null, url => Task.FromResult(Answer(url, _feed)));

        Assert.False(passed);
        Assert.Empty(_fetched);
        Assert.StartsWith("rule: tag-", Assert.Single(_lines), StringComparison.Ordinal);
        Assert.False(StarterFeedCheck.Request.Follow!(new Uri(address)));
    }

    [Theory]
    [InlineData("""{"tags":[{"key":"x\n::error::boo##[warning]","label":"A","description":"d","topics":"","feeds":[]}]}""")]
    [InlineData("""{"tags":[{"key":"ab","label":"A","description":"d","topics":"","feeds":["x\r\n::add-mask::1##[group]"]}]}""")]
    [InlineData("""{"tags":[{"\n::error::boo":1}]}""")]
    public async Task No_line_can_be_a_workflow_command(string json)
    {
        Assert.False(await RunAsync(Encoding.UTF8.GetBytes(json), null, url => Task.FromResult(Answer(url, _feed))));

        Assert.NotEmpty(_lines);
        Assert.All(_lines, line =>
        {
            Assert.DoesNotContain('\n', line);
            Assert.DoesNotContain('\r', line);
            Assert.DoesNotContain("##[", line, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"^\s*::", line);
        });
    }

    private Task<bool> RunAsync(byte[] file, byte[]? older, Func<Uri, Task<SafeResponse>> answer) =>
        StarterFeedCheck.RunAsync(
            file, older is null ? (ReadOnlyMemory<byte>?)null : older,
            (url, _) =>
            {
                lock (_fetched)
                {
                    _fetched.Add(url.AbsoluteUri);
                }

                return answer(url);
            },
            TimeSpan.Zero, _lines.Add, TestContext.Current.CancellationToken);

    private static string Url(string name) => $"https://{name}.example/feed";

    /// <summary>A starter file with these feeds, 15 in a tag.</summary>
    private static byte[] File(IEnumerable<string> feeds) => JsonSerializer.SerializeToUtf8Bytes(
        new
        {
            tags = feeds.Chunk(15).Select((chunk, i) => new { key = $"tag-{i}", label = $"Tag {i}", description = "d", topics = "", feeds = chunk }),
        });

    private static SafeResponse Answer(Uri url, string body) =>
        new() { StatusCode = HttpStatusCode.OK, FinalUrl = url, ContentType = "application/rss+xml", Body = Encoding.UTF8.GetBytes(body) };

    private static SafeResponse Failed(Uri url, SafeHttpError error) => new() { Error = error, FinalUrl = url };
}
