using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.SafeHttp;

namespace Tokama.Tests.Shared.SafeHttp;

internal static class SafeHttpHarness
{
    /// <summary>
    /// A <see cref="SafeHttpClient"/> from the real registration. Always the system clock: a timeout built on a fake
    /// clock never fires.
    /// </summary>
    public static SafeHttpClient Create(
        bool allowLoopback = true, IDnsResolver? resolver = null, HttpMessageHandler? stub = null)
    {
        var services = new ServiceCollection();
        services.AddSafeHttp();
        if (allowLoopback)
        {
            services.AddSingleton(new SafeHttpTestOptions { AllowLoopbackForTests = true });
        }

        if (resolver is not null)
        {
            services.AddSingleton(resolver);
        }

        if (stub is not null)
        {
            services.AddHttpClient(SafeHttpClient.ClientName).ConfigurePrimaryHttpMessageHandler(() => stub);
        }

        return services.BuildServiceProvider().GetRequiredService<SafeHttpClient>();
    }
}
