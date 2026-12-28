using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Tokama.Shared.Hosting;

/// <summary>
/// Base class of every polling worker. Each iteration runs in its own DI scope. After a failure the loop waits
/// <c>min(5 minutes, IdleDelay * 2^min(failures, 6))</c>, where <c>failures</c> counts the consecutive failures
/// including the current one; one success resets the count. All waits use the injected <see cref="TimeProvider"/>.
/// Each success is told to <see cref="WorkerPulse"/>, so that a worker that hangs or always fails can be found.
/// </summary>
public abstract partial class LoopWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger logger) : BackgroundService
{
    private static readonly TimeSpan _maxBackoff = TimeSpan.FromMinutes(5);

    protected abstract TimeSpan IdleDelay { get; }

    /// <returns>true when work was done (run again at once); false to wait <see cref="IdleDelay"/>.</returns>
    protected abstract Task<bool> RunOnceAsync(IServiceProvider services, CancellationToken ct);

    protected sealed override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failures = 0;
        WorkerPulse pulse;
        await using (var scope = scopes.CreateAsyncScope())
        {
            pulse = scope.ServiceProvider.GetRequiredService<WorkerPulse>();
        }

        // Once before the first iteration, so that a worker that never succeeds is found too.
        pulse.Beat(GetType().Name, IdleDelay);
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan delay;
            try
            {
                bool didWork;
                await using (var scope = scopes.CreateAsyncScope())
                {
                    didWork = await RunOnceAsync(scope.ServiceProvider, stoppingToken);
                }

                pulse.Beat(GetType().Name, IdleDelay);
                failures = 0;
                if (didWork)
                {
                    continue;
                }

                delay = IdleDelay;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // A worker loop must survive any failure of one iteration.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                failures++;
                delay = TimeSpan.FromTicks(Math.Min(_maxBackoff.Ticks, IdleDelay.Ticks * (1L << Math.Min(failures, 6))));
                LogIterationFailed(logger, ex, failures, delay);
            }

            try
            {
                await Task.Delay(delay, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Worker iteration failed (failure {Failures}); waiting {Delay}")]
    private static partial void LogIterationFailed(ILogger logger, Exception exception, int failures, TimeSpan delay);
}
