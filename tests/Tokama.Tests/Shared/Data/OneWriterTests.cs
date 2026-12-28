using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Data;

/// <summary>
/// What the locks of the app stand on: a transaction takes the only write lock at its start. Were that no longer so, two
/// transactions could both read before either writes.
/// </summary>
public sealed class OneWriterTests(TestDb db) : IClassFixture<TestDb>
{
    [Fact]
    public async Task A_second_writer_waits_while_a_transaction_is_open_that_has_written_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var first = db.NewContext();
        await using var second = db.NewContext();
        await using var held = await first.Database.BeginTransactionAsync(ct);

        var other = Task.Run(
            async () =>
            {
                second.Feeds.Add(new Feed { Url = "https://second.example/", FetchInterval = TimeSpan.FromHours(1) });
                await second.SaveChangesAsync(ct);
            },
            ct);
        await db.WaitForWritersAsync(1, other);
        Assert.Equal(0, await first.Feeds.CountAsync(ct));

        await held.CommitAsync(ct);
        await other;
        Assert.Equal(1, await first.Feeds.CountAsync(ct));
    }
}
