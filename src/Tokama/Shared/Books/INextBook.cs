namespace Tokama.Shared.Books;

/// <summary>What a reader's weekly book can take. Implemented by Books; not registered while that feature is off.</summary>
public interface INextBook
{
    /// <summary>Of these picks, those that "Worth it" would put in the next book. Empty while the book is off.</summary>
    Task<IReadOnlySet<long>> PicksThatCanJoinAsync(long userId, long[] pickIds, CancellationToken ct);
}
