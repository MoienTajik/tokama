namespace Tokama.Shared.Ai;

/// <summary>
/// Where the digests, books and save notes get the API key to use. The ApiKeys slice implements it for the saved key. Scoped.
/// </summary>
public interface IApiKeySource
{
    /// <summary>
    /// null when there is no row or the row is not valid. Decrypts on every call and caches nothing.
    /// When the stored key can't be read, marks the row invalid (unreadable) and throws
    /// <see cref="Secrets.SecretUnreadableException"/>.
    /// </summary>
    Task<ResolvedApiKey?> GetAsync(CancellationToken ct);

    /// <summary>
    /// The provider refused <paramref name="key"/>. Marks the row invalid (refused) only if it is still the row that
    /// key was read from. A no-op when another key was saved since, it was deleted, or it is already invalid.
    /// </summary>
    Task MarkRefusedAsync(ResolvedApiKey key, CancellationToken ct);
}
