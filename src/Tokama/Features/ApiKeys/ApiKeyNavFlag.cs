using Tokama.Shared.Web.Components.Nav;

namespace Tokama.Features.ApiKeys;

/// <summary>The amber dot on "API key" in the settings menu while there is no working key.</summary>
public sealed class ApiKeyNavFlag(ApiKeyStore store) : INavFlag
{
    public Task<bool> IsRaisedAsync(CancellationToken ct) => store.NeedsAttentionAsync(ct);
}
