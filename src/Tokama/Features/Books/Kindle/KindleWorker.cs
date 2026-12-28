using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Hosting;

namespace Tokama.Features.Books.Kindle;

internal sealed class KindleWorker(
    IServiceScopeFactory scopes, TimeProvider time, ILogger<KindleWorker> logger)
    : LoopWorker(scopes, time, logger)
{
    protected override TimeSpan IdleDelay => TimeSpan.FromSeconds(30);

    protected override async Task<bool> RunOnceAsync(IServiceProvider services, CancellationToken ct) =>
        await services.GetRequiredService<KindleRunner>().RunAsync(ct);
}
