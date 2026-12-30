using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tokama.Features.ApiKeys;
using Tokama.Shared.Ai;

namespace Tokama.Tests.Features.ApiKeys;

public sealed class StoredKeyCheckTests
{
    // Neither the first provider nor the first model: the row decides both.
    [Theory]
    [InlineData("second", "model-b", "model-b")]
    [InlineData("second", "model-off", null)]
    [InlineData("gone", "model-b", null)]
    public async Task Check_again_uses_the_provider_and_the_model_of_the_saved_key(string provider, string model, string? asked)
    {
        var services = new ServiceCollection().AddSingleton<First>().AddSingleton<Second>().BuildServiceProvider();
        var registry = new AiRegistry(
            services, [new("first", typeof(First)), new("second", typeof(Second))], new EveryProviderOn());
        var check = new StoredKeyCheck(new Source(new ResolvedApiKey(provider, model, "sk-ant-test", "1")), registry);

        var outcome = await check.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(asked is null ? null : KeyCheck.Works, outcome);
        Assert.Null(services.GetRequiredService<First>().Asked);
        Assert.Equal(asked, services.GetRequiredService<Second>().Asked);
    }

    private sealed class Source(ResolvedApiKey key) : IApiKeySource
    {
        public Task<ResolvedApiKey?> GetAsync(CancellationToken ct) => Task.FromResult<ResolvedApiKey?>(key);

        public Task MarkRefusedAsync(ResolvedApiKey key, CancellationToken ct) => Task.CompletedTask;
    }

    private abstract class Provider(string id) : IAiProvider
    {
        public string? Asked { get; private set; }

        public string Id => id;

        public IReadOnlyList<AiModel> Models { get; } =
            [Model("model-a", true), Model("model-b", true), Model("model-off", false)];

        public Task<KeyCheck> CheckKeyAsync(string apiKey, string modelId, CancellationToken ct)
        {
            Asked = modelId;
            return Task.FromResult(KeyCheck.Works);
        }

        public Task<AiResult> CompleteAsync(AiRequest request, string apiKey, CancellationToken ct) =>
            throw new NotSupportedException();

        private static AiModel Model(string id, bool enabled) => new(id, id, enabled, 1000, 100, new AiPrice(1, 1, 1, 1));
    }

    private sealed class First() : Provider("first");

    private sealed class Second() : Provider("second");

    private sealed class EveryProviderOn : IOptionsMonitor<AiProviderOptions>
    {
        public AiProviderOptions CurrentValue => new();

        public AiProviderOptions Get(string? name) => new();

        public IDisposable? OnChange(Action<AiProviderOptions, string?> listener) => null;
    }
}
