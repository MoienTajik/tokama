using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Hosting;

namespace Tokama.Features.Icons;

/// <summary>Fetches due icons, apart from the feed worker, so that an icon can never delay or fail a feed.</summary>
internal sealed class IconWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<IconWorker> logger)
    : LoopWorker(scopes, time, logger)
{
    protected override TimeSpan IdleDelay => TimeSpan.FromMinutes(1);

    // Never "again at once": one batch a minute, so the first run does not flood a host that many feeds share.
    protected override async Task<bool> RunOnceAsync(IServiceProvider services, CancellationToken ct)
    {
        await services.GetRequiredService<IconRunner>().RunOnceAsync(ct);
        return false;
    }
}
