using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Hosting;

namespace Tokama.Features.Digests.Run;

/// <summary>
/// Polls again as soon as a run ends, or after 5 seconds, while any run is going; at once after a poll whose runs have
/// all ended; and once a minute when there is nothing to do.
/// </summary>
internal sealed class DigestWorker(
    DigestRunner runner, IServiceScopeFactory scopes, TimeProvider time, ILogger<DigestWorker> logger)
    : LoopWorker(scopes, time, logger)
{
    private static readonly TimeSpan _busyPoll = TimeSpan.FromSeconds(5);
    private readonly TimeProvider _time = time;

    protected override TimeSpan IdleDelay => TimeSpan.FromSeconds(60);

    protected override async Task<bool> RunOnceAsync(IServiceProvider services, CancellationToken ct)
    {
        var claimed = await runner.RunDueAsync(ct);
        var waited = await runner.WaitForRunAsync(_busyPoll, _time, ct);
        return waited || claimed > 0;
    }

    /// <summary>Waits for the runs in flight: the stopping token ends them, within the host's shutdown timeout.</summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await runner.DrainAsync().WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }
}
