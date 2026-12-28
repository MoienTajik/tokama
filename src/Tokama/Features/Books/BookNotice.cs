using Tokama.Features.Books.Writing;
using Tokama.Shared.Ai;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Books;

public enum BookNoticeKind
{
    Writing,
    FirstWriting,
    Skipped,
    Failed,
    NoBook,
}

/// <summary>What stands above the list of books.</summary>
/// <param name="Pieces">For <see cref="BookNoticeKind.Skipped"/>: how many the "See the pieces" button leads to.</param>
/// <param name="KeyButton">For a failure that the reader's API key can mend: the text of the link to it.</param>
/// <param name="CanAsk">Whether "Try again now" is there.</param>
/// <param name="CanLower">For <see cref="BookNoticeKind.Skipped"/>: a smaller minimum would have brought a book.</param>
public sealed record BookNotice(BookNoticeKind Kind, string Title, string Text, int Pieces = 0, string? KeyButton = null, bool CanAsk = false,
    bool CanLower = false)
{
    private static readonly TimeSpan _skippedShown = TimeSpan.FromDays(7);

    /// <summary>The first that fits of: being written, no book this week, failed, no book yet. Nothing while the book is off.</summary>
    /// <param name="newest">The reader's newest book, whatever its status.</param>
    /// <param name="hasReady">Whether any of the reader's books is ready.</param>
    /// <param name="pieces">The reader's pieces and picks at <paramref name="now"/>.</param>
    /// <param name="tried">The pieces of <paramref name="newest"/>, which its next try is written from.</param>
    /// <param name="emails">Whether the reader gets the "book is ready" email.</param>
    public static BookNotice? For(
        Book? newest, bool hasReady, BookSettings? settings, NextBookPieces pieces, IReadOnlyList<BookPiece> tried,
        bool emails, DateTimeOffset now, string zone)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        ArgumentNullException.ThrowIfNull(tried);
        if (settings is not { Enabled: true })
        {
            return null;
        }

        if (newest is { Status: BookStatus.Writing })
        {
            var chapters = StoredContent.TryRead(newest.Content, new HashSet<int>())?.Chapters.Count ?? 0;
            var from = chapters == 0
                ? ""
                : $"{BookWords.Count(chapters, "chapter", "chapters")} from {BookWords.Count(tried.Count(p => !p.Filled), "piece", "pieces")}. ";
            var text = from + (emails
                ? "This takes a few minutes. The page checks again by itself, and Tokama emails you when the book is ready."
                : "This takes a few minutes. The page checks again by itself.");
            return hasReady
                ? new(BookNoticeKind.Writing, $"Writing this {BookWords.Weekday(newest.BookDate)}’s book", text)
                : new(BookNoticeKind.FirstWriting, "Writing your first book", text);
        }

        var next = BookDay.Next(settings, zone, now);
        var counted = pieces.Counted.Count;

        // It stays for a week with the reason of that day, whatever the reader has saved since.
        var skippedSince = settings.LastSkippedAt is { } at && (newest is null || at > newest.CreatedAt);
        if (skippedSince && settings.LastSkippedAt is { } skipped && now - skipped < _skippedShown)
        {
            var why = settings.LastSkippedReason switch
            {
                BookSkipReason.Text => "None of your pieces had enough text to write a book from.",
                BookSkipReason.Picks => "You had fewer pieces than your book needs, and your digests had too few picks to fill it up.",
                _ => "A book needs 2 pieces of your own, saves or picks you marked Worth it, and there were fewer.",
            };
            var nextDay = BookWords.Weekday(BookDay.Date(zone, next));
            var yours = $"Your {BookWords.Count(counted, "piece", "pieces")}";
            var then = counted == 0 ? ""
                : pieces.Expects(settings.Minimum) ? $" {yours} {(counted == 1 ? "is" : "are")} in next {nextDay}’s book."
                : $" {yours} {(counted == 1 ? "waits" : "wait")} for next {nextDay}.";
            return new(
                BookNoticeKind.Skipped, $"No book this {BookWords.Weekday(BookDay.Date(zone, skipped))}",
                why + then + " Nothing was written and nothing was charged.", counted,
                CanLower: settings.LastSkippedReason == BookSkipReason.Picks);
        }

        // A later book day has passed: that failure is over. So is one that is newest only because a later book was deleted.
        if (newest is { Status: BookStatus.Failed, Problem: not BookStore.Stopped } && newest.BookDate == settings.LastBookDay && !skippedSince)
        {
            // What the run and "Try again now" ask too, so the page never promises a try that would end without a call. The
            // row still says that one is coming until that run.
            var tooFew = newest.Problem == BookStore.TooFew || !BookDay.Enough(tried);
            var retryAt = settings.Retrying && !tooFew ? settings.NextAt : null;

            // A try is written from the pieces of its own day, also from those that have left the next book.
            var waiting = settings.Retrying && !tooFew ? tried.Count(p => !p.Filled) : counted;
            var (reason, keyButton) = Reason(tooFew ? BookStore.TooFew : newest.Problem);
            var canTry = !tooFew && keyButton is null;
            var atLimit = BookRetry.AtLimit(settings, now);

            // "Still in your next book" would promise one that may not come of what is left.
            var rest = waiting == 0 ? ""
                : tooFew && !pieces.Expects(settings.Minimum)
                    ? $"Your {BookWords.Count(waiting, "piece", "pieces")} {(waiting == 1 ? "waits" : "wait")} for next {BookWords.Weekday(BookDay.Date(zone, next))}."
                    : Waiting(retryAt, waiting, now, zone);
            var text = rest.Length == 0 ? reason : $"{reason} {rest}";
            return new(
                BookNoticeKind.Failed, $"This {BookWords.Weekday(newest.BookDate)}’s book didn’t work",
                canTry && atLimit ? text + " You’ve tried twice today. You can try again by hand tomorrow." : text,
                KeyButton: keyButton, CanAsk: canTry && !atLimit);
        }

        if (hasReady)
        {
            return null;
        }

        var time = BookWords.BookTime(next, zone);
        if (pieces.Expects(settings.Minimum))
        {
            return new(BookNoticeKind.NoBook, "No book yet", $"Your first book comes on {time}. It will be here to download.");
        }

        var missing = counted >= 2 ? "See “Next book” for what is missing." : "It needs 2 pieces of your own by then.";
        return new(BookNoticeKind.NoBook, "No book yet", $"Your first book can come on {time}. {missing}");
    }

    private static string Waiting(DateTimeOffset? retryAt, int pieces, DateTimeOffset now, string zone)
    {
        var waiting = $"Your {BookWords.Count(pieces, "piece", "pieces")} {(pieces == 1 ? "is" : "are")} still in your next book";
        if (retryAt is not { } at)
        {
            return waiting + ".";
        }

        return (BookDay.Date(zone, at).DayNumber - BookDay.Date(zone, now).DayNumber) switch
        {
            <= 0 => waiting + ", and Tokama tries again today.",
            1 => waiting + ", and Tokama tries again tomorrow.",
            _ => waiting + ".",
        };
    }

    private static (string Reason, string? KeyButton) Reason(string? problem) => problem switch
    {
        BookStore.TooFew => ("This book no longer has enough pieces to write it.", null),
        AiErrorKinds.NoKey => ("Tokama writes the book with your own API key, and none is saved.", "Add your API key"),
        AiErrorKinds.KeyInvalid => ("The AI provider refused your API key.", "Replace your API key"),
        AiErrorKinds.KeyUnreadable => ("Tokama couldn’t read your saved API key. Save it again and you’re back.", "Replace your API key"),
        AiErrorKinds.ModelUnavailable =>
            ("Tokama no longer uses the model your API key was saved with. Save your key again and it gets the current one.", "Replace your API key"),
        AiErrorKinds.AiPermissionDenied => ("Your API key works, but the AI provider doesn’t let it use the model Tokama writes with.", null),
        AiErrorKinds.AiQuotaExhausted => ("Your account at the AI provider is out of credit or has reached its spending limit.", null),
        AiErrorKinds.AiRefused => ("The AI declined to write from these pieces.", null),
        AiErrorKinds.AiRateLimited => ("The AI provider is limiting requests on your API key right now.", null),
        AiErrorKinds.AiOverloaded or AiErrorKinds.AiError or AiErrorKinds.Timeout => ("The AI provider was too busy to answer.", null),
        AiErrorKinds.BadModelAnswer or AiErrorKinds.AnswerTruncated =>
            ("The answer didn’t pass Tokama’s checks, so it was thrown away.", null),
        _ => ("Something went wrong on Tokama’s side.", null),
    };
}
