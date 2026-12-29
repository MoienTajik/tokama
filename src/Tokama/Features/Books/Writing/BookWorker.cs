using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Data;
using Tokama.Shared.Hosting;

namespace Tokama.Features.Books.Writing;

/// <summary>Claims the weekly book when its time has come.</summary>
internal sealed class BookWorker(WorkClaimer claimer, IServiceScopeFactory scopes, TimeProvider time, ILogger<BookWorker> logger)
    : LoopWorker(scopes, time, logger)
{
    private static readonly ClaimSpec _claim = new("book_settings", "id", "next_at", "locked_until", "enabled");

    private readonly IServiceScopeFactory _scopes = scopes;
    private readonly ILogger _logger = logger;

    protected override TimeSpan IdleDelay => TimeSpan.FromSeconds(30);

    protected override async Task<bool> RunOnceAsync(IServiceProvider services, CancellationToken ct) => await RunDueAsync(ct) > 0;

    /// <summary>One pass: claims one book and writes it to the end. One at a time, so that two books never share the memory of the host.</summary>
    /// <returns>1 when the book was claimed, else 0.</returns>
    internal async Task<int> RunDueAsync(CancellationToken stopping)
    {
        // First, so that a change of the time zone moves the book before anything asks whether it is due.
        await using (var scope = _scopes.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<BookStore>().FollowZoneAsync(stopping);
        }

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
            _logger.ClaimLost();
        }
#pragma warning disable CA1031 // A failed run must not end the worker. The lease and the attempt count bound it.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            // The type and the stack only: a database message can quote the row.
            var failure = ex.GetType().Name;
            _logger.BookCrashed(failure, ex.StackTrace);
        }
    }
}
