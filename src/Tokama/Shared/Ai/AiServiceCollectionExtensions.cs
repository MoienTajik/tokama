using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tokama.Shared.Ai.Providers.Anthropic;

namespace Tokama.Shared.Ai;

public static class AiServiceCollectionExtensions
{
    /// <summary>
    /// Registers the AI registry and every shipped provider. Safe to call more than once.
    /// </summary>
    public static IServiceCollection AddAi(this IServiceCollection services)
    {
        if (services.Any(d => d.ServiceType == typeof(AiRegistry)))
        {
            return services;
        }

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<AiRegistry>();
        services.AddAiProvider<AnthropicProvider>();
        return services;
    }

    /// <summary>Registers one provider with its options (<c>Ai:Providers:&lt;id&gt;</c>). Safe to call more than once.</summary>
    public static IServiceCollection AddAiProvider<T>(this IServiceCollection services)
        where T : class, IAiProvider, IAiProviderSetup
    {
        if (services.Any(d => d.ImplementationInstance is AiProviderRegistration r && r.ProviderType == typeof(T)))
        {
            return services;
        }

        var id = T.ProviderId;
        services.AddOptions<AiProviderOptions>(id)
            .BindConfiguration($"Ai:Providers:{id}")
            .Validate(
                AiProviderOptions.IsValid,
                $"Ai:Providers:{id}: Timeout must be 1 second to 15 minutes.")
            .ValidateOnStart();
        T.AddProviderServices(services);
        services.AddSingleton<T>();
        services.AddSingleton(new AiProviderRegistration(id, typeof(T)));
        return services;
    }
}
