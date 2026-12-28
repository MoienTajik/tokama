using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Updates;

/// <summary>For <c>ReviewHost</c>: a newer release is known, so the chip and Settings, About show it.</summary>
public static class UpdatesReviewData
{
    public static async Task InsertAsync(string connectionString)
    {
        await using var db = new TokamaDbContext(TestDb.Options(connectionString));
        var state = await db.UpdateStates.SingleAsync();
        state.LatestVersion = "1.5.0";
        state.LatestPublishedAt = new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
        state.LatestNotes =
            "Books can now be filled up in a thin week.\nFeeds on your own network, after you allow each address.\n"
            + "Fixed: a digest could start twice after a restart.";
        state.AnsweredAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
    }
}
