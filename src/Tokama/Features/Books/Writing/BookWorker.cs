using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Data;
using Tokama.Shared.Hosting;

namespace Tokama.Features.Books.Writing;

/// <summary>Claims the readers whose book time has come, one at a time. Nothing is claimed for an account that is not active.</summary>
internal sealed class BookWorker(WorkClaimer claimer, IServiceScopeFactory scopes, TimeProvider time, ILogger<BookWorker> logger)
    : LoopWorker(scopes, time, logger)
{
    private static readonly ClaimSpec _claim = new(
        "book_settings", "user_id", "next_at", "locked_until",
        "enabled AND EXISTS (SELECT 1 FROM users u WHERE u.id = book_settings.user_id AND u.status = 'active')");

    private readonly IServiceScopeFactory _scopes = scopes;
    private readonly ILogger _logger = logger;

    protected override TimeSpan IdleDelay => TimeSpan.FromSeconds(30);

    protected override async Task<bool> RunOnceAsync(IServiceProvider services, CancellationToken ct) => await RunDueAsync(ct) > 0;

    /// <summary>One pass: claims one book and writes it to the end. One at a time, because four digests share the memory of this host.</summary>
    /// <returns>The number of readers claimed.</returns>
    internal async Task<int> RunDueAsync(CancellationToken stopping)
    {
        var claims = await claimer.ClaimAsync(_claim, 1, BookRun.Lease, stopping);
        foreach (var claim in claims)
        {
            await RunAsync(claim, stopping);
        }

        return claims.Count;
    }

    private async Task RunAsync(WorkClaim claim, CancellationToken stopping)
    {
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<BookRun>().RunAsync(claim, stopping);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // Shutdown: the book is claimed again after the lease.
        }
        catch (ClaimLostException)
        {
            _logger.ClaimLost(claim.Id);
        }
#pragma warning disable CA1031 // One reader's failure must not end the pass. The lease and the attempt count bound it.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            // The type and the stack only: a database message can quote the row.
            var failure = ex.GetType().Name;
            _logger.BookCrashed(claim.Id, failure, ex.StackTrace);
        }
    }
}
