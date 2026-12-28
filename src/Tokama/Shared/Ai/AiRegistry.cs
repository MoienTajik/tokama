using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Tokama.Shared.Ai;

public sealed record AiProviderRegistration(string Id, Type ProviderType);

/// <summary>The enabled providers. A provider switched off with <c>Ai:Providers:&lt;id&gt;:Enabled=false</c> is never constructed.</summary>
public sealed class AiRegistry
{
    public AiRegistry(
        IServiceProvider services, IEnumerable<AiProviderRegistration> registrations, IOptionsMonitor<AiProviderOptions> options)
    {
        Providers = [.. registrations
            .Where(r => options.Get(r.Id).Enabled)
            .Select(r => (IAiProvider)services.GetRequiredService(r.ProviderType))];
    }

    public IReadOnlyList<IAiProvider> Providers { get; }

    public IAiProvider? Find(string id) => Providers.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal));
}
