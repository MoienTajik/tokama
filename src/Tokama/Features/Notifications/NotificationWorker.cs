using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Hosting;

namespace Tokama.Features.Notifications;

internal sealed class NotificationWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<NotificationWorker> logger)
    : LoopWorker(scopes, time, logger)
{
    protected override TimeSpan IdleDelay => TimeSpan.FromSeconds(30);

    protected override Task<bool> RunOnceAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<NotificationRunner>().RunAsync(ct);
}
