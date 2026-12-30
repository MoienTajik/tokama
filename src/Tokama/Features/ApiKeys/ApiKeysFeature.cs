using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Ai;
using Tokama.Shared.Hosting;
using Tokama.Shared.Web.Components.Nav;

namespace Tokama.Features.ApiKeys;

/// <summary>
/// The user's own AI API key. Saving a key checks it with the provider, protects it with <c>ISecretProtector</c> and
/// stores it. The workers decrypt it once per run.
/// </summary>
public sealed class ApiKeysFeature : IFeature
{
    public void AddServices(FeatureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var services = context.Services;
        services.AddAi();
        services.AddScoped<ApiKeyStore>();
        context.AddNavLink<ApiKeyNavFlag>("API key", "/settings/api-key", 20, NavArea.Settings, "key");
        services.AddScoped<IApiKeySource, ApiKeySource>();
        services.AddScoped<StoredKeyCheck>();
        services.AddSingleton<LastKeyCheck>();
    }
}
