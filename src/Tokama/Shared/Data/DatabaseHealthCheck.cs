using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Tokama.Shared.Data;

/// <summary>
/// Whether the database can be read, for <c>/health</c>. The answer is kept for 5 seconds: the address answers without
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
    private Task? _read; // the newest read, also one that was given up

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
    // tests. Task.Run, because a database call can block its thread before it returns a task, and no limit acts on that;
    // WaitAsync, because not every step stops when the token does.
    private async Task<bool> AskAsync()
    {
        // A call that blocks cannot be stopped, and it keeps its thread. While one is still out, the database is down
        // and no other is sent after it, or a disk that hangs would hold one more thread with each question.
        if (_read is { IsCompleted: false })
        {
            return false;
        }

        using var limit = new CancellationTokenSource(_limit);
        try
        {
            _read = Task.Run(() => ReadAccountAsync(limit.Token), limit.Token);
            await _read.WaitAsync(limit.Token);
            return true;
        }
        catch (Exception)
        {
            // Whatever it is, the answer is "down", and it is kept: an exception that got out would be asked again by
            // the next request.
            return false;
        }
    }

    // A real read, not only a connection: a database that opens and cannot be read is down too.
    private async Task ReadAccountAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TokamaDbContext>().Accounts.AnyAsync(ct);
    }
}
