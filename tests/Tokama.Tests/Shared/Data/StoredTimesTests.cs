using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Data;

/// <summary>
/// Times are stored as whole numbers of microseconds. Their order and equality must be the same for LINQ and for SQL
/// of our own, or due rows are picked wrong and a lease no longer matches.
/// </summary>
public sealed class StoredTimesTests(TestDb db) : IClassFixture<TestDb>
{
    [Fact]
    public async Task Times_a_microsecond_apart_keep_their_order_and_a_time_equals_itself_in_any_offset()
    {
        var ct = TestContext.Current.CancellationToken;
        var first = new DateTimeOffset(2026, 12, 21, 23, 59, 59, TimeSpan.Zero).AddMicroseconds(999999);
        var second = first.AddMicroseconds(1); // the next day
        var elsewhere = second.AddMicroseconds(1).ToOffset(TimeSpan.FromHours(-7));
        await using (var write = db.NewContext())
        {
            foreach (var (name, due) in new[] { ("c", elsewhere), ("a", first), ("b", second) })
            {
                write.Feeds.Add(new Feed { Url = $"https://{name}.example/", NextFetchAt = due, FetchInterval = TimeSpan.FromHours(1) });
            }

            await write.SaveChangesAsync(ct);
        }

        await using var read = db.NewContext();

        Assert.Equal(
            ["https://a.example/", "https://b.example/", "https://c.example/"],
            await read.Feeds.OrderBy(f => f.NextFetchAt).Select(f => f.Url).ToListAsync(ct));
        Assert.Equal("https://b.example/", await read.Feeds.Where(f => f.NextFetchAt == second).Select(f => f.Url).SingleAsync(ct));
        Assert.Equal(1, await read.Feeds.CountAsync(f => f.NextFetchAt < second, ct));
        var asSql = await read.Database
            .SqlQuery<string>($"SELECT url AS \"Value\" FROM feeds WHERE next_fetch_at <= {second.ToOffset(TimeSpan.FromHours(5))} ORDER BY next_fetch_at")
            .ToListAsync(ct);
        Assert.Equal(["https://a.example/", "https://b.example/"], asSql);
        Assert.Equal(elsewhere, await read.Feeds.MaxAsync(f => f.NextFetchAt, ct));
    }

    [Fact]
    public async Task The_times_in_a_list_are_stored_as_the_same_numbers()
    {
        var ct = TestContext.Current.CancellationToken;
        var at = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.FromHours(2)).AddMicroseconds(5);
        await using (var write = db.NewContext())
        {
            write.BookSettings.Add(new BookSettings
            {
                DayOfWeek = 1,
                LocalTime = new TimeOnly(7, 0),
                Minimum = 3,
                AskedAt = [at],
                RunStarts = [at],
            });
            await write.SaveChangesAsync(ct);
        }

        await using var read = db.NewContext();

        var number = (at.ToUnixTimeMilliseconds() * 1000) + 5;
        var stored = await read.Database
            .SqlQuery<string>($"SELECT asked_at || run_starts AS \"Value\" FROM book_settings").SingleAsync(ct);
        Assert.Equal($"[{number}][{number}]", stored);
        Assert.Equal(at, Assert.Single((await read.BookSettings.SingleAsync(ct)).AskedAt));
    }
}
