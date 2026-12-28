using Microsoft.Extensions.DependencyInjection;

namespace Tokama.Shared.Ai;

/// <summary>What <c>AddAiProvider&lt;T&gt;()</c> needs to know about a provider before it is built.</summary>
public interface IAiProviderSetup
{
    static abstract string ProviderId { get; }

    /// <summary>Registers what only this provider needs, such as its named <c>HttpClient</c>.</summary>
    static abstract void AddProviderServices(IServiceCollection services);
}
