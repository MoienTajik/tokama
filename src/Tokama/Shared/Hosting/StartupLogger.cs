using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Tokama.Shared.Hosting;

/// <summary>Logs the enabled features once, when the host starts.</summary>
internal sealed partial class StartupLogger(FeatureSet features, ILogger<StartupLogger> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var names = string.Join(", ", features.Enabled.Select(FeatureContext.NameOf));
        LogStarted(logger, names);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Tokama started with features: {Features}")]
    private static partial void LogStarted(ILogger logger, string features);
}
