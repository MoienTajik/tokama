using Tokama.Shared.Feeds;

namespace Tokama.Tests.Shared.Feeds;

public sealed class FeedDatesTests
{
    [Theory]
    [InlineData("Mon, 21 Dec 2026 10:00:00 GMT", "2026-12-21T10:00:00Z")]
    [InlineData("Mon, 21 Dec 2026 10:00:00 +0100", "2026-12-21T09:00:00Z")]
    [InlineData("Mon, 21 Dec 2026 10:00:00 EST", "2026-12-21T15:00:00Z")]
    [InlineData("Mon, 21 Dec 2026 10:00:00 PDT", "2026-12-21T17:00:00Z")]
    [InlineData("21 Dec 2026 10:00 +0000", "2026-12-21T10:00:00Z")]
    [InlineData("Tue, 21 Dec 2026 10:00:00 GMT", "2026-12-21T10:00:00Z")] // the weekday is wrong, and ignored
    [InlineData("Monday, 21 December 2026 10:00:00 GMT", "2026-12-21T10:00:00Z")]
    [InlineData("21 Dec 26 10:00:00 GMT", "2026-12-21T10:00:00Z")]
    [InlineData("  Mon,   21 Dec 2026   10:00:00   GMT ", "2026-12-21T10:00:00Z")]
    [InlineData("21 Dec 2026 10:00:00", "2026-12-21T10:00:00Z")]
    [InlineData("2026-12-21T10:00:00Z", "2026-12-21T10:00:00Z")]
    [InlineData("2026-12-21T12:00:00+02:00", "2026-12-21T10:00:00Z")]
    [InlineData("2026-12-21T10:00:00.123456789Z", "2026-12-21T10:00:00.1234567Z")]
    [InlineData("2026-12-21", "2026-12-21T00:00:00Z")]
    [InlineData("2026-12-21 10:00:00", "2026-12-21T10:00:00Z")]
    public void Dates_are_read_as_UTC(string text, string expected)
    {
        Assert.True(FeedDates.TryParse(text, out var utc));
        Assert.Equal(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), utc);
        Assert.Equal(TimeSpan.Zero, utc.Offset);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    [InlineData("yesterday")]
    [InlineData("0000-00-00")]
    [InlineData("32 Dec 2026 10:00:00 GMT")]
    [InlineData("1969-12-31T00:00:00Z")]
    [InlineData("9999-12-31T23:59:59Z")]
    public void Anything_else_is_unknown(string? text) => Assert.False(FeedDates.TryParse(text, out _));
}
