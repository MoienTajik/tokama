using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Notifications;

/// <summary>Reads and writes <c>notification_settings</c>.</summary>
public sealed class NotificationSettingsStore(TokamaDbContext db, TimeProvider time)
{
    public Task<NotificationSetting?> GetAsync(long userId, CancellationToken ct) =>
        db.NotificationSettings.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == userId, ct);

    /// <summary>Whether this reader turned the weekly book on. The caller asks first whether the host has the feature.</summary>
    public Task<bool> BookIsOnAsync(long userId, CancellationToken ct) =>
        db.BookSettings.AnyAsync(s => s.UserId == userId && s.Enabled, ct);

    /// <summary>One upsert.</summary>
    public Task SaveAsync(long userId, bool digestReady, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        return db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO notification_settings (user_id, digest_ready, updated_at)
            VALUES ({userId}, {digestReady}, {now})
            ON CONFLICT (user_id) DO UPDATE SET digest_ready = EXCLUDED.digest_ready, updated_at = EXCLUDED.updated_at
            """,
            ct);
    }
}
