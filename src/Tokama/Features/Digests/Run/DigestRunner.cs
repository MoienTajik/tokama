using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Hosting;

namespace Tokama.Features.Digests.Run;

/// <summary>
/// Claims due schedules and keeps up to <c>Parallelism</c> runs going. A run that ends frees its place for the next
/// claim, so a slow one holds back nobody. One caller at a time: the worker's loop.
/// </summary>
internal sealed class DigestRunner(
    IServiceScopeFactory scopes, WorkClaimer claimer, IOptions<DigestsOptions> options, ILogger<DigestRunner> logger)
{
    /// <summary>
    /// The most one run spends on the provider, waits included. Shorter than <see cref="Schedule.RunLease"/>, so a live
    /// run never loses its claim to another.
    /// </summary>
    public static readonly TimeSpan Budget = TimeSpan.FromMinutes(15);

    private static readonly ClaimSpec _claim = new("schedules", "profile_id", "next_due_at", "locked_until");

    private readonly WorkPlaces _places = new();

    /// <summary>Claims as many due profiles as there are free places and starts their runs. It does not wait for them.</summary>
    /// <returns>The number of profiles claimed.</returns>
    public async Task<int> RunDueAsync(CancellationToken stopping)
    {
        var free = _places.Free(options.Value.Parallelism);
        if (free <= 0)
        {
            return 0;
        }

        var claims = await claimer.ClaimAsync(_claim, free, Schedule.RunLease, stopping);
        foreach (var claim in claims)
        {
            _places.Start(() => RunOneAsync(claim, stopping));
        }

        return claims.Count;
    }

    /// <inheritdoc cref="WorkPlaces.WaitAsync"/>
    public Task<bool> WaitForRunAsync(TimeSpan atMost, TimeProvider time, CancellationToken stopping) =>
        _places.WaitAsync(atMost, time, stopping);

    /// <summary>Ends when every run started so far has ended. It never fails.</summary>
    public Task DrainAsync() => _places.DrainAsync();

    private async Task RunOneAsync(WorkClaim claim, CancellationToken stopping)
    {
        try
        {
            // A scope each: two runs never share a DbContext.
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<DigestRun>().RunAsync(claim, stopping);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // Shutdown: the next claim after the lease marks the run abandoned.
        }
#pragma warning disable CA1031 // The run handles its own failures; nothing that escapes may end the host.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            var failure = ex.GetType().Name;
            logger.RunCrashed(0, claim.Id, 0, failure, ex.StackTrace);
        }
    }
}
