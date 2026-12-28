using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Tokama.Shared.SafeHttp;

public static class SafeHttpServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="SafeHttpClient"/>, the only way to fetch a user-supplied URL. Called from the
    /// <c>AddServices</c> of each feature that fetches such URLs, never from a host <c>Program</c>. Safe to call more
    /// than once.
    /// </summary>
    public static IServiceCollection AddSafeHttp(this IServiceCollection services)
    {
        if (services.Any(d => d.ServiceType == typeof(SafeHttpClient)))
        {
            return services;
        }

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IDnsResolver, SystemDnsResolver>();
        services.TryAddSingleton(new SafeHttpTestOptions());
        AddClient(services, SafeHttpClient.ClientName, SafeConnector.CreateHandler);
        AddClient(services, SafeHttpClient.HomeClientName, SafeConnector.CreateHomeHandler);
        services.TryAddSingleton(sp => new HomeHostCheck(
            sp.GetRequiredService<IDnsResolver>(), sp.GetRequiredService<SafeHttpTestOptions>()));
        services.TryAddSingleton(sp => new SafeHttpClient(
            sp.GetRequiredService<IHttpClientFactory>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<SafeHttpTestOptions>()));
        return services;
    }

    private static void AddClient(
        IServiceCollection services, string name, Func<IDnsResolver, SafeHttpTestOptions, HttpMessageHandler> handler) =>
        services.AddHttpClient(name, client =>
            {
                client.Timeout = Timeout.InfiniteTimeSpan; // SafeHttpClient owns the timeout
                // HTTP/3 (QUIC) bypasses ConnectCallback and therefore the address guard. Never raise this.
                client.DefaultRequestVersion = HttpVersion.Version11;
                client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
                client.DefaultRequestHeaders.UserAgent.ParseAdd(SafeHttpClient.UserAgent);
            })
            .ConfigurePrimaryHttpMessageHandler(sp => handler(
                sp.GetRequiredService<IDnsResolver>(), sp.GetRequiredService<SafeHttpTestOptions>()))
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan) // SocketsHttpHandler rotates connections itself
            .RemoveAllLoggers(); // URLs can carry private feed tokens; keep them out of logs
}
