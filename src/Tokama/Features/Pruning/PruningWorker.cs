using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Hosting;

namespace Tokama.Features.Pruning;

/// <summary>Wakes often and lets <see cref="PruneRunner"/> decide whether the day's pass is due.</summary>
internal sealed class PruningWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<PruningWorker> logger)
    : LoopWorker(scopes, time, logger)
{
    protected override TimeSpan IdleDelay => TimeSpan.FromMinutes(15);

    protected override async Task<bool> RunOnceAsync(IServiceProvider services, CancellationToken ct)
    {
        await services.GetRequiredService<PruneRunner>().RunIfDueAsync(ct);
        return false;
    }
}
