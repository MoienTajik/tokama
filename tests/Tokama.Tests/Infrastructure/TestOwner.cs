using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// The one person of the template database, with the one profile. Two different ids that are not 1, so that a test sees
/// a mixed-up id or a claim's row id used as one. A unique index on <c>users</c> refuses a second person.
/// </summary>
public static class TestOwner
{
    public const long Id = 1001;
    public const long ProfileId = 2002;

    internal static async Task AddAsync(TokamaDbContext db)
    {
        // What setup makes; the fixed day is older than anything a test seeds.
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO users (id, status, created_at)
            OVERRIDING SYSTEM VALUE VALUES (1001, 'active', '2020-01-01Z');
            INSERT INTO profiles (id, user_id, created_at) OVERRIDING SYSTEM VALUE VALUES (2002, 1001, '2020-01-01Z');
            CREATE UNIQUE INDEX one_person ON users ((true));
            """);
    }
}
