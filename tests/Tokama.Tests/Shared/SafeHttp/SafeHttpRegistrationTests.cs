using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.SafeHttp;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.SafeHttp;

public sealed class SafeHttpRegistrationTests
{
    [Fact]
    public void AddSafeHttp_twice_registers_once()
    {
        var services = new ServiceCollection();
        services.AddSafeHttp().AddSafeHttp();

        Assert.Single(services, d => d.ServiceType == typeof(SafeHttpClient));
        Assert.Single(services, d => d.ServiceType == typeof(IDnsResolver));
        Assert.NotNull(services.BuildServiceProvider().GetRequiredService<SafeHttpClient>());
    }

    [Fact]
    public async Task The_loopback_switch_cannot_be_set_from_configuration()
    {
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/", () => "ok"));
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SafeHttp:AllowLoopbackForTests"] = "true",
                ["AllowLoopbackForTests"] = "true",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSafeHttp();
        using var provider = services.BuildServiceProvider();

        Assert.False(provider.GetRequiredService<SafeHttpTestOptions>().AllowLoopbackForTests);
        Assert.Null(provider.GetRequiredService<SafeHttpTestOptions>().RouteForTests);
        var response = await provider.GetRequiredService<SafeHttpClient>()
            .GetAsync(server.Url("/"), new SafeRequestOptions(), TestContext.Current.CancellationToken);

        Assert.Equal(SafeHttpError.Blocked, response.Error);
        Assert.Equal(0, server.Requests);
    }
}
