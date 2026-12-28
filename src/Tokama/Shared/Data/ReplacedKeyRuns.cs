using Tokama.Shared.Data.Entities;

namespace Tokama.Shared.Data;

/// <summary>
/// The runs that stopped on the reader's API key and whose cause is gone: a valid key was saved after they started.
/// <c>Run now</c> does not count such a run, so the button works when <c>/today</c> offers it: the page says "Ready" for
/// the run when the reader also has interests and feeds.
/// </summary>
public static class ReplacedKeyRuns
{
    // Values of digests.error_kind, a stored contract owned by Digests.
    private static readonly string[] _keyKinds = ["no_key", "key_invalid", "key_unreadable", "model_unavailable"];

    /// <summary>Whether a run with this error stopped on the reader's API key.</summary>
    public static bool IsKeyKind(string? errorKind) => _keyKinds.Contains(errorKind);

    public static IQueryable<Digest> WithReplacedKey(this TokamaDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);

        // Saving a key is what sets a valid row's updated_at.
        return db.Digests.Where(d => _keyKinds.Contains(d.ErrorKind!)
            && db.ApiKeys.Any(k => k.Status == ApiKeyStatus.Valid && k.UpdatedAt > d.StartedAt));
    }
}
