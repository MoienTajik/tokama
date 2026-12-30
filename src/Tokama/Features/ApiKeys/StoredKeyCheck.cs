using Tokama.Shared.Ai;
using Tokama.Shared.Secrets;

namespace Tokama.Features.ApiKeys;

/// <summary>"Check again": tests the stored key with the model it was saved with. Only the outcome leaves this class.</summary>
public sealed class StoredKeyCheck(IApiKeySource apiKeys, AiRegistry registry)
{
    /// <summary>
    /// Null when there was nothing to test: no usable key, or its model is no longer enabled. A refused key is marked
    /// on its row.
    /// </summary>
    public async Task<KeyCheck?> RunAsync(CancellationToken ct)
    {
        ResolvedApiKey? key;
        try
        {
            key = await apiKeys.GetAsync(ct);
        }
        catch (SecretUnreadableException)
        {
            return null;   // the source has marked the row
        }

        if (key is null
            || registry.Find(key.Provider) is not { } provider
            || !provider.Models.Any(m => m.Enabled && m.Id == key.Model))
        {
            return null;
        }

        var check = await provider.CheckKeyAsync(key.Key, key.Model, ct);
        if (check == KeyCheck.Refused)
        {
            await apiKeys.MarkRefusedAsync(key, ct);
        }

        return check;
    }
}
