namespace Tokama.Shared.Books;

/// <summary>
/// What the "book is ready" email says of a book. Implemented by Books; not registered while that
/// feature is off, and then no such email is written.
/// </summary>
public interface IReadyBooks
{
    /// <summary>Null when it is not a ready book of this reader, or one that does not open.</summary>
    Task<ReadyBook?> FindAsync(long userId, long bookId, CancellationToken ct);
}

/// <param name="Title">Model output: clean it before it is shown.</param>
public sealed record ReadyBook(string Title, int Chapters, int Minutes, ReadyBookKindle Kindle);

public enum ReadyBookKindle
{
    /// <summary>Nothing to say: Send to Kindle is switched off, or the reader has an address and no send of this book is on its way.</summary>
    None,

    /// <summary>A send of this book waits or was handed over.</summary>
    OnItsWay,

    /// <summary>The weekly book is on and has no Kindle address.</summary>
    Offer,
}
