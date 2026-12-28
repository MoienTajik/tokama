using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tokama.Shared.Ai;
using Tokama.Shared.Ai.Providers.Anthropic;

namespace Tokama.Tests.Shared.Ai;

public sealed class AiRegistryTests
{
    private static ServiceProvider Build(params (string Key, string Value)[] settings)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings.ToDictionary(s => s.Key, s => (string?)s.Value)).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddLogging();
        services.AddAi();
        services.AddAi();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    private static AiModelCatalog.CatalogLoad Load(string json) => AiModelCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(json)), "inline");

    private static string Catalog(string modelExtras = "", string contextTokens = "1000", string maxOutput = "100") => $$"""
        { "models": [ { "id": "m", "enabled": true, "contextTokens": {{contextTokens}}, "maxOutputTokens": {{maxOutput}},
          "price": { "inputPerMTok": 1, "outputPerMTok": 1, "cacheReadPerMTok": 1, "cacheWritePerMTok": 1 }
          {{modelExtras}} } ] }
        """;

    [Fact]
    public void AddAi_twice_holds_the_anthropic_provider_enabled_by_default()
    {
        using var sp = Build();

        var registry = sp.GetRequiredService<AiRegistry>();

        Assert.Equal("anthropic", Assert.Single(registry.Providers).Id);
        Assert.Same(registry.Providers[0], registry.Find("anthropic"));
    }

    [Fact]
    public void A_provider_switched_off_in_configuration_is_absent_and_never_built()
    {
        using var sp = Build(("Ai:Providers:anthropic:Enabled", "false"));

        var registry = sp.GetRequiredService<AiRegistry>();

        Assert.Empty(registry.Providers);
        Assert.Null(registry.Find("anthropic"));
    }

    [Fact]
    public void A_setting_that_is_not_a_boolean_fails_instead_of_silently_enabling()
    {
        using var sp = Build(("Ai:Providers:anthropic:Enabled", "maybe"));

        Assert.ThrowsAny<Exception>(() => sp.GetRequiredService<AiRegistry>());
    }

    [Fact]
    public void Out_of_range_options_fail_validation()
    {
        using var sp = Build(("Ai:Providers:anthropic:Timeout", "00:16:00"));

        Assert.Throws<OptionsValidationException>(() => sp.GetRequiredService<IOptionsMonitor<AiProviderOptions>>().Get("anthropic"));
    }

    [Fact]
    public void The_shipped_catalog_has_sonnet_enabled_as_the_only_enabled_model_with_its_exact_limits()
    {
        var catalog = AiModelCatalog.Load(typeof(AnthropicProvider).Assembly, "Tokama.Shared.Ai.Providers.Anthropic.models.json");

        var sonnet = Assert.Single(catalog.Models, m => m.Enabled);
        Assert.Equal("claude-sonnet-5-6", sonnet.Id);
        Assert.Equal(1_000_000, sonnet.ContextTokens);
        Assert.Equal(128_000, sonnet.MaxOutputTokens);
        Assert.Null(sonnet.LongContext);
        var haiku = Assert.Single(catalog.Models, m => !m.Enabled);
        Assert.Equal("claude-haiku-5-5", haiku.Id);
        Assert.Equal(100_000, haiku.LongContext!.AbovePromptTokens);
    }

    [Fact]
    public void The_catalog_rejects_a_long_context_threshold_at_or_above_the_context_window()
    {
        var extras = """, "longContextPrice": { "abovePromptTokens": 1000, "inputPerMTok": 1, "outputPerMTok": 1, "cacheReadPerMTok": 1, "cacheWritePerMTok": 1 }""";

        var ex = Assert.Throws<InvalidOperationException>(() => Load(Catalog(extras)));

        Assert.Contains("abovePromptTokens", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1000", "2000")] // max output above the context window
    [InlineData("0", "0")]
    public void The_catalog_rejects_impossible_token_limits(string context, string maxOutput)
    {
        Assert.Throws<InvalidOperationException>(() => Load(Catalog(contextTokens: context, maxOutput: maxOutput)));
    }

    [Fact]
    public void The_catalog_rejects_a_negative_price()
    {
        var json = Catalog().Replace("\"inputPerMTok\": 1", "\"inputPerMTok\": -1", StringComparison.Ordinal);

        Assert.Throws<InvalidOperationException>(() => Load(json));
    }

    [Fact]
    public void The_catalog_rejects_a_duplicate_id_and_a_catalog_with_nothing_enabled()
    {
        var model = """{ "id": "m", "enabled": true, "contextTokens": 1000, "maxOutputTokens": 100, "price": { "inputPerMTok": 1, "outputPerMTok": 1, "cacheReadPerMTok": 1, "cacheWritePerMTok": 1 } }""";

        Assert.Throws<InvalidOperationException>(() => Load($$"""{ "models": [ {{model}}, {{model}} ] }"""));
        Assert.Throws<InvalidOperationException>(() => Load($$"""{ "models": [ {{model.Replace("true", "false", StringComparison.Ordinal)}} ] }"""));
    }
}
