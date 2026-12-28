using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Tokama.Shared.Hosting;

/// <summary>
/// Whether every worker of this process still finishes its iterations, for <c>/health</c>. The address is anonymous,
/// so the answer says only that one is late, never which.
/// </summary>
internal sealed class WorkerHealthCheck(WorkerPulse pulse) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(
            pulse.Late().Count > 0 ? new HealthCheckResult(context.Registration.FailureStatus) : HealthCheckResult.Healthy());
    }
}
