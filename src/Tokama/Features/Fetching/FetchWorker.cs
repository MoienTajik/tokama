using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Hosting;

namespace Tokama.Features.Fetching;

/// <summary>
/// Fetches due feeds. Claims again at once while places are free; otherwise as soon as a fetch ends, or after 5 seconds.
/// </summary>
internal sealed class FetchWorker(
    FetchRunner runner, IServiceScopeFactory scopes, TimeProvider time, ILogger<FetchWorker> logger)
    : LoopWorker(scopes, time, logger)
{
    private static readonly TimeSpan _poll = TimeSpan.FromSeconds(5);

    protected override TimeSpan IdleDelay => _poll;

    protected override async Task<bool> RunOnceAsync(IServiceProvider services, CancellationToken ct)
    {
        var claimed = await runner.StartDueAsync(ct);

        // A claim can be all give-backs, and the feeds behind them wait: claim again while places are free.
        return (claimed > 0 && runner.HasFreePlace) || await runner.WaitForPlaceAsync(_poll, ct);
    }

    /// <summary>Waits for the fetches in flight: the stopping token ends them, within the host's shutdown timeout.</summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await runner.DrainAsync().WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }
}
