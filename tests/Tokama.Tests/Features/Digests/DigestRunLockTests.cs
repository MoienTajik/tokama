using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;
using static Tokama.Tests.Features.Digests.DigestAnswers;
using static Tokama.Tests.Features.Digests.DigestHarness;

namespace Tokama.Tests.Features.Digests;

/// <summary>The lock a run holds on its schedule row, between the check of its lease and what it writes under it.</summary>
public sealed class DigestRunLockTests(PostgresFixture postgres) : DigestTestBase(postgres)
{
    [Fact]
    public async Task A_worker_that_stalls_after_its_lease_check_is_not_overtaken_when_the_lease_ends()
    {
        var world = await DigestWorld.CreateAsync(Db);
        await world.FourItemsAsync();
        var held = new HeldAfterTheCheck();
        using var stalled = DigestHarness.Create(
            Db, [Answer(Json(Pick("1")))],
            services: services => services.ConfigureDbContext<TokamaDbContext>(o => o.AddInterceptors(held)));
        using var second = DigestHarness.Create(
            Db, [Answer(Json(Pick("1")))], clock: new FakeTimeProvider(Now + Schedule.RunLease + TimeSpan.FromMinutes(1)));

        var one = stalled.RunAsync();
        await held.Reached.WaitAsync(TimeSpan.FromSeconds(60), Ct);
        var two = Task.Run(() => second.RunAsync(), Ct);
        // With the lock the second worker passes the row by or waits for it; without it, it is done well within this time.
        await Task.WhenAny(two, Task.Delay(TimeSpan.FromSeconds(3), Ct));
        held.Release();
        await one;
        await two;

        Assert.Equal(1, stalled.Handler.Requests.Count + second.Handler.Requests.Count);
        Assert.Single(await world.DigestsAsync());
    }

    /// <summary>Holds a run at its first write, which comes right after the check of its lease.</summary>
    private sealed class HeldAfterTheCheck : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _writes;

        public Task Reached => _reached.Task;

        public void Release() => _released.TrySetResult();

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.Sql().Contains("UPDATE digests", StringComparison.Ordinal) && Interlocked.Increment(ref _writes) == 1)
            {
                _reached.SetResult();
                await _released.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
            }

            return result;
        }
    }
}
