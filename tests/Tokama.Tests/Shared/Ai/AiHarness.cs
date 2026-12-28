using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Tokama.Shared.Ai;

namespace Tokama.Tests.Shared.Ai;

/// <summary>
/// A real service provider (<c>ValidateOnBuild</c>, real <c>IHttpClientFactory</c> pipeline) with the provider's primary
/// handler swapped for a <see cref="RecordedHttpHandler"/>, trace logging captured, and a fake clock.
/// </summary>
public sealed class AiHarness<TProvider> : IDisposable
    where TProvider : class, IAiProvider, IAiProviderSetup
{
    private readonly ServiceProvider _services;

    private AiHarness(ServiceProvider services, RecordedHttpHandler handler, CapturingLoggerProvider logs)
    {
        _services = services;
        Handler = handler;
        Logs = logs;
    }

    public RecordedHttpHandler Handler { get; }

    public CapturingLoggerProvider Logs { get; }

    public TProvider Provider => _services.GetRequiredService<TProvider>();

    internal static AiHarness<TProvider> Build(
        string fixtureDirectory, IEnumerable<StubStep> steps, IReadOnlyDictionary<string, string?>? settings)
    {
        var config = new Dictionary<string, string?>();
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            config[key] = value;
        }

        var handler = new RecordedHttpHandler(fixtureDirectory, steps);
        var logs = new CapturingLoggerProvider();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(config).Build());
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
        services.AddSingleton<TimeProvider>(new FakeTimeProvider());
        services.AddAiProvider<TProvider>();
        services.ConfigureAll<HttpClientFactoryOptions>(o => o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = handler));
        return new AiHarness<TProvider>(services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }), handler, logs);
    }

    public void Dispose() => _services.Dispose();
}

public static class AiHarness
{
    public static AiHarness<TProvider> Create<TProvider>(
        string fixtureDirectory, IEnumerable<StubStep> steps, IReadOnlyDictionary<string, string?>? settings = null)
        where TProvider : class, IAiProvider, IAiProviderSetup =>
        AiHarness<TProvider>.Build(fixtureDirectory, steps, settings);
}
