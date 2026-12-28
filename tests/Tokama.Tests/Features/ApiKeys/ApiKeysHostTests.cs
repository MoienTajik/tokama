using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.ApiKeys;
using Tokama.Shared.Ai;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.ApiKeys;

/// <summary>What the slice needs from a host: nothing to configure.</summary>
public sealed class ApiKeysHostTests(TestDb db) : IClassFixture<TestDb>
{
    [Fact]
    public async Task The_app_starts_with_no_ApiKeys_setting_at_all()
    {
        using var host = TestHosts.BuildWithAllWorkers(db.ConnectionString);

        await host.StartAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public void Every_provider_has_page_wording_and_an_unknown_one_throws()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<Microsoft.Extensions.Configuration.IConfiguration>(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        services.AddAi();
        using var provider = services.BuildServiceProvider();

        foreach (var registration in provider.GetServices<AiProviderRegistration>())
        {
            var ai = (IAiProvider)provider.GetRequiredService(registration.ProviderType);
            Assert.False(string.IsNullOrEmpty(ProviderCopy.For(ai.Id).Vendor));
        }

        Assert.Throws<InvalidOperationException>(() => ProviderCopy.For("openai"));
    }

}
