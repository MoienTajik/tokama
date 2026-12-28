using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Schedules;

/// <summary>
/// The rules of <c>next_due_at</c> and <c>locked_until</c> that Digests relies on; see the doc comments on
/// <c>Schedule</c>. Claiming is in <see cref="ScheduleClaimTests"/>.
/// </summary>
public sealed class ScheduleContractTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _amsterdam = "Europe/Amsterdam";

    [Fact]
    public async Task A_save_never_writes_the_lease_and_never_cancels_a_run_that_is_due()
    {
        await using var s = await ScheduleSession.StartAsync(db);
        await s.SaveAsync("1234567", ["07:00"], _amsterdam);
        var now = s.Factory.Clock.GetUtcNow();
        var due = now.AddMinutes(-1);
        var lease = now.AddMinutes(10);
        await s.SetAsync(due, lease);

        await s.SaveAsync("12345", ["09:00", "21:00"], "Asia/Tokyo");

        var row = await s.RowAsync();
        Assert.Equal(lease, row!.LockedUntil);
        Assert.Equal(due, row.NextDueAt);
        Assert.Equal("Asia/Tokyo", row.TimeZone);
        Assert.Equal([1, 2, 3, 4, 5], row.Days);
        Assert.Equal([new TimeOnly(9, 0), new TimeOnly(21, 0)], row.Times);
    }

    [Fact]
    public async Task A_row_that_is_not_due_gets_the_next_slot_of_the_new_values()
    {
        await using var s = await ScheduleSession.StartAsync(db);
        await s.SaveAsync("1234567", ["07:00"], _amsterdam);

        await s.SaveAsync("1234567", ["23:00"], _amsterdam);   // 22:00 UTC: later today

        Assert.Equal(new DateTimeOffset(2026, 12, 21, 22, 0, 0, TimeSpan.Zero), (await s.RowAsync())!.NextDueAt);
    }
}
