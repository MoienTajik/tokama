using Tokama.Features.Books;
using Tokama.Shared.Data.Entities;

namespace Tokama.Tests.Features.Books;

/// <summary>Days are the reader's calendar days. "Now" is Monday 2026-12-21 13:00 in Amsterdam.</summary>
public sealed class BookWordsTests
{
    private const string _zone = "Europe/Amsterdam";

    private static readonly DateTimeOffset _now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(BookPieceKind.Save, "2026-12-21T06:00:00Z", "Saved today")]
    [InlineData(BookPieceKind.Save, "2026-12-20T23:30:00Z", "Saved today")] // 00:30 on the 21st in Amsterdam
    [InlineData(BookPieceKind.Save, "2026-12-20T12:00:00Z", "Saved yesterday")]
    [InlineData(BookPieceKind.Pick, "2026-12-20T12:00:00Z", "Worth it, yesterday")]
    [InlineData(BookPieceKind.Save, "2026-12-19T12:00:00Z", "Saved on Saturday")]
    [InlineData(BookPieceKind.Pick, "2026-12-17T12:00:00Z", "Worth it, on Thursday")]
    [InlineData(BookPieceKind.Save, "2026-12-16T12:00:00Z", "Saved 5 days ago")]
    [InlineData(BookPieceKind.Pick, "2026-11-25T12:00:00Z", "Worth it, 26 days ago")]
    public void When_a_piece_was_chosen(BookPieceKind kind, string at, string words) =>
        Assert.Equal(words, BookWords.Chosen(kind, At(at), _now, _zone));

    [Theory]
    [InlineData("2026-12-21T20:00:00Z", "Leaves today")]
    [InlineData("2026-12-21T23:30:00Z", "Leaves tomorrow")]
    [InlineData("2026-12-23T12:00:00Z", "Leaves on Wednesday")]
    public void When_a_piece_leaves(string leaves, string words) =>
        Assert.Equal(words, BookWords.Leaves(At(leaves), _now, _zone));

    [Fact]
    public void The_book_time_is_in_the_readers_zone() =>
        Assert.Equal("Sunday 27 December, about 07:00", BookWords.BookTime(At("2026-12-27T06:00:00Z"), _zone));

    // None of these may say that a book is written only from what the reader chose.
    [Fact]
    public void The_leads_and_the_off_card()
    {
        Assert.Equal(
            "The books Tokama wrote for you. Each one is an e-book: download it, or have it emailed to your Kindle.", BookWords.BooksLead);
        Assert.Equal(
            "Once a week Tokama writes a short e-book from the pages you saved and the picks you marked Worth it: new chapters, with links to the "
            + "originals. In a week with few of those it adds the best other picks from your digests. "
            + "Download it here, or have it emailed to your Kindle.",
            BookWords.SettingsLead);
        Assert.Equal(
            "Up to 30 minutes of reading, shorter in a small week, as an e-book you download or get on your Kindle. You choose the day and the smallest size of a book.",
            BookWords.OffCard);
    }

    private static DateTimeOffset At(string instant) =>
        DateTimeOffset.Parse(instant, System.Globalization.CultureInfo.InvariantCulture);
}
