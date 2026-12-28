using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tokama.Shared.Hosting;

namespace Tokama.Features.Fetching.Pages;

/// <summary>
/// Reads article pages, apart from <see cref="FetchWorker"/>: a feed's read never waits for a page, and a page holds none
/// of the fetch places. When this fails, as before the migration of <c>item_pages</c> has run, feeds are read as ever.
/// </summary>
internal sealed class PageWorker(
    IServiceScopeFactory scopes, TimeProvider time, IOptions<FetchingOptions> options, ILogger<PageWorker> logger)
    : LoopWorker(scopes, time, logger)
{
    protected override TimeSpan IdleDelay => TimeSpan.FromMinutes(1);

    protected override async Task<bool> RunOnceAsync(IServiceProvider services, CancellationToken ct) =>
        options.Value.ReadPages && await services.GetRequiredService<PageRunner>().RunOnceAsync(ct);
}
