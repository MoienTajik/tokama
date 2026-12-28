using Tokama.Shared.Data.Entities;
using Tokama.Shared.Scheduling;

namespace Tokama.Features.Books.Writing;

/// <summary>The rules of a book day. Pure, for a table of tests.</summary>
internal static class BookDay
{
    /// <summary>The first run and the next two mornings.</summary>
    public const short MaxAttempts = 3;

    /// <summary>Of one reader in 24 hours, however they are started: the last guard of what a day can cost.</summary>
    public const int MaxStarts = 5;

    public const int MaxPieces = 30;

    private const int _leastPieces = 3;
    private const int _daysBetween = 7;
    private const int _leastOwn = 2;
    private static readonly int[] _everyDay = [1, 2, 3, 4, 5, 6, 7];

    /// <summary>The first book time after <paramref name="after"/> that is at least a week after the last book's day.</summary>
    public static DateTimeOffset Next(BookSettings settings, string zone, DateTimeOffset after)
    {
        var next = Following(settings, zone, after);
        while (!IsFree(settings, zone, next))
        {
            next = Following(settings, zone, next);
        }

        return next;
    }

    /// <summary>
    /// The book time that a claimed row is due for; null when none is, so no book starts. <paramref name="due"/> can be old:
    /// the reader changed the zone or the day since, or the host was off. After a long stop it is the latest one.
    /// </summary>
    public static DateTimeOffset? Slot(BookSettings settings, string zone, DateTimeOffset due, DateTimeOffset now)
    {
        // A day more than a week: over the change to winter time a week has an hour more.
        var slot = Following(settings, zone, now.AddDays(-8));
        for (var next = Following(settings, zone, slot); next <= now; next = Following(settings, zone, next))
        {
            slot = next;
        }

        // Two zones are at most 26 hours apart. A slot long before the due time is last week's, of a reader who moved west.
        return slot > due.AddDays(-2) && IsFree(settings, zone, slot) ? slot : null;
    }

    /// <summary>The reader's time on the next day after <paramref name="now"/> that is later than the day of the last try, so a changed time gives no second try that day.</summary>
    public static DateTimeOffset NextTry(BookSettings settings, string zone, DateTimeOffset lastTry, DateTimeOffset now)
    {
        var next = ScheduleMath.NextDue(zone, _everyDay, [settings.LocalTime], now);
        return Date(zone, next) > Date(zone, lastTry) ? next : ScheduleMath.NextDue(zone, _everyDay, [settings.LocalTime], next);
    }

    public static DateOnly Date(string zone, DateTimeOffset at) => DateOnly.FromDateTime(ScheduleMath.ToLocal(zone, at).DateTime);

    /// <summary>
    /// What a book of this time is written from: at most thirty of the pieces chosen by then, oldest first. A pointer gets a
    /// place only when no piece with a text needs it.
    /// </summary>
    public static List<BookPiece> Choose(IEnumerable<BookPiece> pieces, DateTimeOffset dueAt) =>
        [.. pieces.Where(p => p.ChosenAt <= dueAt).OrderBy(p => p.IsPointer).ThenBy(p => p.ChosenAt).Take(MaxPieces).OrderBy(p => p.ChosenAt)];

    /// <summary>
    /// Whether a book is written from these pieces: the minimum is reached, or there are three and one of them would have
    /// left by the next book. Pointers count, but they alone make no book.
    /// </summary>
    public static bool Writes(IReadOnlyCollection<BookPiece> pieces, int minimum, DateTimeOffset nextBook) =>
        Enough(pieces) && (pieces.Count >= minimum || pieces.Any(p => p.LeavesAt < nextBook));

    /// <summary>
    /// The least a try is written from: three pieces, one of them with a text. A first try has that; a later one may not,
    /// when the reader has taken pieces away.
    /// </summary>
    public static bool Enough(IReadOnlyCollection<BookPiece> pieces) => pieces.Count >= _leastPieces && pieces.Any(p => !p.IsPointer);

    /// <summary>Whether picks may fill up a book from these pieces of the reader's own.</summary>
    public static bool CanFill(IReadOnlyCollection<BookPiece> own) => OwnMissing(own) == 0;

    /// <summary>How many more pieces of their own the reader needs before picks fill up the rest: two, and one of them with a text.</summary>
    public static int OwnMissing(IReadOnlyCollection<BookPiece> own) =>
        Math.Max(_leastOwn - own.Count, own.Any(p => !p.IsPointer) ? 0 : 1);

    /// <summary>Why these pieces of the reader's own, filled up or not, gave no book.</summary>
    public static BookSkipReason WhySkipped(IReadOnlyCollection<BookPiece> own) =>
        own.Count < _leastOwn ? BookSkipReason.Own
        : own.All(p => p.IsPointer) ? BookSkipReason.Text
        : BookSkipReason.Picks;

    private static DateTimeOffset Following(BookSettings settings, string zone, DateTimeOffset after) =>
        ScheduleMath.NextDue(zone, [settings.DayOfWeek], [settings.LocalTime], after);

    private static bool IsFree(BookSettings settings, string zone, DateTimeOffset at) =>
        settings.LastBookDay is not { } last || Date(zone, at) >= last.AddDays(_daysBetween);
}
