using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Auth;

namespace Tokama.Shared.Data;

/// <summary>
/// Turns the signed-in user into the profile a request is about. Pages, endpoints and view components pass their
/// <c>ICurrentUser</c>; code below them takes <c>long profileId</c>. It takes no user id, so a caller cannot ask for
/// another user's profile. No request ever carries a profile id. If one ever does, its ownership check goes in this
/// class and nowhere else.
/// </summary>
public static class ProfileLookup
{
    /// <summary>The id of the signed-in user's profile. The only place that answers "which profile is this request about".</summary>
    public static async Task<long> DefaultIdAsync(TokamaDbContext db, ICurrentUser user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(user);
        var userId = user.UserId;
        var id = await db.Profiles.AsNoTracking()
            .Where(p => p.UserId == userId)
            .Select(p => (long?)p.Id)
            .SingleOrDefaultAsync(ct);
        return id ?? throw new InvalidOperationException("The user has no profile.");
    }
}
