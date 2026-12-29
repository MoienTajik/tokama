namespace Tokama.Features.Books;

/// <summary>What a press on the book's card leaves in TempData, for one look at the schedule page.</summary>
internal static class BookFlags
{
    public const string Saved = "book.saved";
    public const string Stopped = "book.stopped";

    /// <summary>The day and the minimum of a form whose time was refused. Set together.</summary>
    public const string RefusedDay = "book.refused.day";
    public const string RefusedMinimum = "book.refused.minimum";

    public const string KindleSaved = "book.kindle.saved";
    public const string KindleSent = "book.kindle.sent";
    public const string KindleLimit = "book.kindle.limit";
    public const string KindleRefused = "book.kindle.refused";
    public const string KindleChange = "book.kindle.change";
    public const string KindleOpen = "book.kindle.open";
}
