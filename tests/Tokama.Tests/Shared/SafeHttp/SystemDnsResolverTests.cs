using System.Net;
using Tokama.Shared.SafeHttp;

namespace Tokama.Tests.Shared.SafeHttp;

public sealed class SystemDnsResolverTests
{
    [Fact]
    public async Task At_most_16_lookups_run_at_once_and_a_slot_returns_when_the_real_lookup_ends()
    {
        var ct = TestContext.Current.CancellationToken;
        var lookups = new List<TaskCompletionSource<IPAddress[]>>();
        var resolver = new SystemDnsResolver(
            _ =>
            {
                var source = new TaskCompletionSource<IPAddress[]>(TaskCreationOptions.RunContinuationsAsynchronously);
                lock (lookups)
                {
                    lookups.Add(source);
                }

                return source.Task;
            },
            new SemaphoreSlim(16, 16));

        // 16 callers give up at once. Their lookups keep running, so their slots stay taken.
        using var cancelled = new CancellationTokenSource();
        var first = Enumerable.Range(0, 16).Select(_ => resolver.ResolveAsync("a.example", cancelled.Token)).ToArray();
        await cancelled.CancelAsync();
        foreach (var task in first)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        }

        Assert.Equal(16, lookups.Count);

        // The 17th does not start a lookup. It ends cancelled when its own token fires.
        using var seventeenth = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => resolver.ResolveAsync("b.example", seventeenth.Token));
        Assert.Equal(16, lookups.Count);

        // One real lookup ends: the next call starts its lookup.
        lookups[0].SetResult([IPAddress.Loopback]);
        var next = resolver.ResolveAsync("c.example", ct);
        await WaitForAsync(() => lookups.Count == 17);
        lookups[16].SetResult([IPAddress.Loopback]);
        Assert.Equal([IPAddress.Loopback], await next);
    }

    [Fact]
    public async Task A_lookup_that_throws_when_it_starts_gives_its_slot_back()
    {
        var resolver = new SystemDnsResolver(_ => throw new InvalidOperationException("boom"), new SemaphoreSlim(1, 1));

        for (var i = 0; i < 3; i++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveAsync("a.example", TestContext.Current.CancellationToken));
        }
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.True(condition());
    }
}
