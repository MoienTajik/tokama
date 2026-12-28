using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Tokama.Features.Fetching;
using Tokama.Shared.Text;

namespace Tokama.Tests.Features.Fetching;

public sealed class SmallPartsTests
{
    [Theory]
    [InlineData("public, max-age=3600", 3600)]
    [InlineData("MAX-AGE=60", 60)]
    [InlineData("max-age=\"120\"", 120)]
    [InlineData("no-cache, max-age=5 , public", 5)]
    public void Max_age_is_read_from_the_header(string header, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), CacheControl.MaxAge(header));

    [Theory]
    [InlineData("s-maxage=10")]
    [InlineData("max-age=abc")]
    [InlineData("no-cache")]
    [InlineData("")]
    [InlineData(null)]
    public void Anything_else_gives_null(string? header) => Assert.Null(CacheControl.MaxAge(header));

    [Fact]
    public void Nul_is_removed_a_lone_surrogate_becomes_a_replacement_and_a_pair_is_kept()
    {
        Assert.Equal("ab", DbText.Clean("a\0b"));
        Assert.Equal("a\uFFFDb\uFFFD", DbText.Clean("a\ud800b\udc00"));
        Assert.Equal("a😀b", DbText.Clean("a😀b"));
        Assert.Null(DbText.Clean(null));
        Assert.Equal("", DbText.Clean(""));
    }

    private static HostThrottle Throttle(FakeTimeProvider clock, TimeSpan gap) =>
        new(clock, Options.Create(new FetchingOptions { MinHostGap = gap }));

    [Fact]
    public void A_busy_host_gives_later_times_5_seconds_apart_and_holds_back_no_other_host()
    {
        var start = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(start);
        var throttle = Throttle(clock, TimeSpan.FromSeconds(2));

        var first = throttle.TryEnter("a.example", out _);
        Assert.Equal(TimeSpan.Zero, first!.Wait);
        Assert.Null(throttle.TryEnter("a.example", out var second));
        Assert.Null(throttle.TryEnter("a.example", out var third));
        Assert.Equal((start.AddSeconds(5), start.AddSeconds(10)), (second, third));
        Assert.Equal(TimeSpan.Zero, throttle.TryEnter("b.example", out _)!.Wait);

        clock.Advance(TimeSpan.FromSeconds(30)); // the queue is in the past: it starts again from now
        Assert.Null(throttle.TryEnter("a.example", out var later));
        Assert.Equal(start.AddSeconds(35), later);

        first.Dispose();
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(TimeSpan.FromSeconds(1), throttle.TryEnter("a.example", out _)!.Wait);
    }
}
