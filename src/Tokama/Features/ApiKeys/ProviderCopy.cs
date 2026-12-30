namespace Tokama.Features.ApiKeys;

/// <param name="Vendor">The company that bills the key: "Anthropic".</param>
/// <param name="Product">What the reader calls the model family: "Claude".</param>
/// <param name="Placeholder">What a key looks like at its start.</param>
public sealed record ProviderCopyEntry(string Vendor, string Product, string Placeholder);

/// <summary>
/// The page's wording for each provider. There is no fallback: the page also holds that provider's steps and links, and a
/// generic text above Anthropic's steps would be wrong. A new provider adds its entry with its steps.
/// </summary>
public static class ProviderCopy
{
    private static readonly Dictionary<string, ProviderCopyEntry> _entries = new(StringComparer.Ordinal)
    {
        ["anthropic"] = new("Anthropic", "Claude", "sk-ant-…"),
    };

    public static ProviderCopyEntry For(string providerId) =>
        _entries.TryGetValue(providerId, out var entry)
            ? entry
            : throw new InvalidOperationException($"The API key page has no wording for provider '{providerId}'.");
}
