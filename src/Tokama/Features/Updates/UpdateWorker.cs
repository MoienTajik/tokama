using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Hosting;

namespace Tokama.Features.Updates;

/// <summary>Wakes often and lets <see cref="UpdateCheck"/> decide whether the day's request is due.</summary>
internal sealed class UpdateWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<UpdateWorker> logger)
    : LoopWorker(scopes, time, logger)
{
    protected override TimeSpan IdleDelay => TimeSpan.FromHours(1);

    protected override async Task<bool> RunOnceAsync(IServiceProvider services, CancellationToken ct)
    {
        await services.GetRequiredService<UpdateCheck>().RunAsync(ct);
        return false;
    }
}
