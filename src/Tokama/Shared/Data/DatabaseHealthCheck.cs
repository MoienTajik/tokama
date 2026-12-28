using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Tokama.Shared.Data;

/// <summary>
/// Whether the database answers, for <c>/health</c>. The answer is kept for 5 seconds: the address answers without
/// sign-in, so anybody can ask it as fast as they like, and each question takes a connection of the pool that the pages use.
/// </summary>
internal sealed class DatabaseHealthCheck(IServiceScopeFactory scopes, TimeProvider time) : IHealthCheck, IDisposable
{
    private static readonly TimeSpan _keep = TimeSpan.FromSeconds(5);

    // Npgsql alone gives up on a database that hangs after 15 seconds or more. Shorter than _keep, so the requests that
    // waited for a slow question do not ask again one after another.
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(3);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private (long AskedAt, bool Up)? _last;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_last is not { } last || time.GetElapsedTime(last.AskedAt) >= _keep)
            {
                var askedAt = time.GetTimestamp(); // not the wall clock: that one can be set back
                _last = last = (askedAt, await AskAsync());
            }

            return last.Up ? HealthCheckResult.Healthy() : new HealthCheckResult(context.Registration.FailureStatus);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    // No token of a request: the answer is for every request of the next 5 seconds. The limit runs on real time, also in
    // tests. WaitAsync, because not every step of Npgsql stops when the token does.
    private async Task<bool> AskAsync()
    {
        using var limit = new CancellationTokenSource(_limit);
        try
        {
            return await CanConnectAsync(limit.Token).WaitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task<bool> CanConnectAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TokamaDbContext>().Database.CanConnectAsync(ct);
    }
}
