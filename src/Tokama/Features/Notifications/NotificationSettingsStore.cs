using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Notifications;

/// <summary>Reads and writes <c>notification_settings</c>.</summary>
public sealed class NotificationSettingsStore(TokamaDbContext db, TimeProvider time)
{
    public Task<NotificationSetting?> GetAsync(CancellationToken ct) => db.NotificationSettings.AsNoTracking().SingleOrDefaultAsync(ct);

    /// <summary>Whether the weekly book is turned on. The caller asks first whether the host has the feature.</summary>
    public Task<bool> BookIsOnAsync(CancellationToken ct) => db.BookSettings.AnyAsync(s => s.Enabled, ct);

    /// <summary>One upsert.</summary>
    public Task SaveAsync(bool digestReady, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        return db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO notification_settings (id, digest_ready, updated_at)
            VALUES (1, {digestReady}, {now})
            ON CONFLICT (id) DO UPDATE SET digest_ready = EXCLUDED.digest_ready, updated_at = EXCLUDED.updated_at
            """,
            ct);
    }
}
