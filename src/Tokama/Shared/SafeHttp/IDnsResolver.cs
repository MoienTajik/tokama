using System.Net;

namespace Tokama.Shared.SafeHttp;

internal interface IDnsResolver
{
    Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct);
}

/// <summary>
/// The system resolver. <see cref="Dns.GetHostAddressesAsync(string)"/> cannot be cancelled: a cancelled call leaves its
/// thread-pool work running. So at most 16 lookups run at once in the process, and a slot comes back only when the real
/// lookup ends, not when the caller gives up. Slow or hostile DNS can then hold 16 slots, never more.
/// </summary>
internal sealed class SystemDnsResolver : IDnsResolver
{
    private const int _processSlotCount = 16;

    private static readonly SemaphoreSlim _processSlots = new(_processSlotCount, _processSlotCount);

    private readonly Func<string, Task<IPAddress[]>> _lookup;
    private readonly SemaphoreSlim _slots;

    public SystemDnsResolver()
        : this(static host => Dns.GetHostAddressesAsync(host), _processSlots)
    {
    }

    /// <summary>The test seam: a fake lookup and a slot counter of its own.</summary>
    internal SystemDnsResolver(Func<string, Task<IPAddress[]>> lookup, SemaphoreSlim slots)
    {
        _lookup = lookup;
        _slots = slots;
    }

    public async Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct)
    {
        await _slots.WaitAsync(ct).ConfigureAwait(false);
        Task<IPAddress[]> lookup;
        try
        {
            // No token: the task must track the real lookup, because the slot is released when it ends.
            lookup = _lookup(host);
        }
        catch
        {
            _slots.Release();
            throw;
        }

        _ = lookup.ContinueWith(
            static (task, slots) =>
            {
                _ = task.Exception; // observed here, so a lookup nobody waits for any more is not an unobserved fault
                ((SemaphoreSlim)slots!).Release();
            },
            _slots,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        return await lookup.WaitAsync(ct).ConfigureAwait(false);
    }
}
