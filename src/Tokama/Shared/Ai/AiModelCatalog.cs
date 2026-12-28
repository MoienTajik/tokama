using System.Reflection;
using System.Text.Json;

namespace Tokama.Shared.Ai;

/// <summary>
/// Loads and validates a provider's embedded <c>models.json</c>. Prices, limits and the adapter's per-model request
/// settings are reviewed, versioned data, never code.
/// </summary>
public static class AiModelCatalog
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip };

    public static CatalogLoad Load(Assembly assembly, string resourceName)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{resourceName}' not found.");
        return Load(stream, resourceName);
    }

    public static CatalogLoad Load(Stream json, string sourceName)
    {
        ArgumentNullException.ThrowIfNull(json);
        CatalogFile file;
        try
        {
            file = JsonSerializer.Deserialize<CatalogFile>(json, _json) ?? throw new JsonException("empty");
        }
        catch (JsonException)
        {
            throw new InvalidOperationException($"{sourceName}: not a valid model catalog.");
        }

        var models = new List<AiModel>();
        var requests = new Dictionary<string, IReadOnlyDictionary<string, JsonElement>>(StringComparer.Ordinal);
        foreach (var m in file.Models ?? [])
        {
            if (string.IsNullOrWhiteSpace(m.Id) || requests.ContainsKey(m.Id))
            {
                throw new InvalidOperationException($"{sourceName}: a model id is blank or duplicated ('{m.Id}').");
            }

            var model = ToModel(m, sourceName);
            models.Add(model);
            requests[model.Id] = m.Request ?? [];
        }

        if (!models.Any(m => m.Enabled))
        {
            throw new InvalidOperationException($"{sourceName}: no model is enabled.");
        }

        return new CatalogLoad(models, requests);
    }

    private static AiModel ToModel(ModelEntry m, string source)
    {
        if (m.ContextTokens <= 0 || m.MaxOutputTokens <= 0 || m.MaxOutputTokens > m.ContextTokens)
        {
            throw new InvalidOperationException($"{source}: model '{m.Id}' needs 0 < maxOutputTokens <= contextTokens.");
        }

        var price = ToPrice(m.Price, m.Id, source);
        AiLongContextPrice? longContext = null;
        if (m.LongContextPrice is { } l)
        {
            if (l.AbovePromptTokens <= 0 || l.AbovePromptTokens >= m.ContextTokens)
            {
                throw new InvalidOperationException($"{source}: model '{m.Id}' needs 0 < longContextPrice.abovePromptTokens < contextTokens.");
            }

            longContext = new AiLongContextPrice(l.AbovePromptTokens, ToPrice(l, m.Id, source));
        }

        return new AiModel(m.Id!, m.DisplayName ?? m.Id!, m.Enabled, m.ContextTokens, m.MaxOutputTokens, price, longContext);
    }

    private static AiPrice ToPrice(PriceEntry? p, string? id, string source)
    {
        if (p is null || p.InputPerMTok < 0 || p.OutputPerMTok < 0 || p.CacheReadPerMTok < 0 || p.CacheWritePerMTok < 0)
        {
            throw new InvalidOperationException($"{source}: model '{id}' has a missing or negative price.");
        }

        return new AiPrice(p.InputPerMTok, p.OutputPerMTok, p.CacheReadPerMTok, p.CacheWritePerMTok);
    }

    /// <summary>All models (disabled ones too) and each model's adapter-only <c>request</c> block, keyed by model id.</summary>
    public sealed record CatalogLoad(IReadOnlyList<AiModel> Models, IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>> Request);

    private sealed class CatalogFile
    {
        public List<ModelEntry>? Models { get; set; }
    }

    private sealed class ModelEntry
    {
        public string? Id { get; set; }

        public string? DisplayName { get; set; }

        public bool Enabled { get; set; }

        public int ContextTokens { get; set; }

        public int MaxOutputTokens { get; set; }

        public PriceEntry? Price { get; set; }

        public LongContextEntry? LongContextPrice { get; set; }

        public Dictionary<string, JsonElement>? Request { get; set; }
    }

    private class PriceEntry
    {
        public decimal InputPerMTok { get; set; }

        public decimal OutputPerMTok { get; set; }

        public decimal CacheReadPerMTok { get; set; }

        public decimal CacheWritePerMTok { get; set; }
    }

    private sealed class LongContextEntry : PriceEntry
    {
        public int AbovePromptTokens { get; set; }
    }
}
