using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tokama.Shared.Ai;
using Tokama.Shared.Ai.Providers.Anthropic;

namespace Tokama.Tests.Shared.Ai.Providers.Anthropic;

public sealed class AnthropicProviderTests : AiProviderConformanceTests<AnthropicProvider>
{
    protected override string FixtureDirectory { get; } =
        Path.Combine(AppContext.BaseDirectory, "Shared", "Ai", "Providers", "Anthropic", "Fixtures");

    protected override string ExpectedBaseUri => "https://api.anthropic.com/";

    protected override IEnumerable<string> ExtraLeakFixtures =>
    [
        "complete-refusal", "error-billing", "error-permission-denied", "error-bad-request", "error-workspace-spend-limit",
        "error-org-spend-limit", "error-credit-balance", "error-contract-spend-limit", "error-ramp-limit",
    ];

    protected override IEnumerable<string> ExtraKeyCheckLeakFixtures =>
    [
        "keycheck-org-on-hold", "keycheck-creator-not-member", "error-permission-denied", "error-credit-balance",
        "error-org-spend-limit", "error-workspace-spend-limit", "error-quota-exhausted", "error-contract-spend-limit",
        "error-billing", "error-ramp-limit", "error-rate-limited", "error-overloaded", "error-bad-request",
    ];

    protected override AiRequest SampleRequest() => Sample();

    internal static AiRequest Sample(bool cacheable = true) =>
        new("claude-sonnet-5-6", "You rank feed items.", $"Rank these. {PromptMarker}", 16000, new AiHints(cacheable));

    protected override string? ReadCredential(RecordedRequest request) =>
        request.Headers.TryGetValue("Authorization", out var auth) && auth.StartsWith("Bearer ", StringComparison.Ordinal)
            ? auth["Bearer ".Length..]
            : request.Headers.GetValueOrDefault("x-api-key");

    [Fact]
    public async Task The_request_has_exactly_the_documented_shape_and_nothing_else()
    {
        using var h = Harness(StubStep.Respond("complete-ok"), StubStep.Respond("complete-ok"), StubStep.Respond("keycheck-ok"));

        await h.Provider.CompleteAsync(SampleRequest(), Key, TestContext.Current.CancellationToken);
        await h.Provider.CompleteAsync(Sample(cacheable: false), Key, TestContext.Current.CancellationToken);
        await h.Provider.CheckKeyAsync(Key, "claude-sonnet-5-6", TestContext.Current.CancellationToken);

        var cached = h.Handler.Requests[0];
        using var body = ParseBody(cached);
        var root = body.RootElement;
        Assert.Equal(HttpMethod.Post, cached.Method);
        Assert.Equal("https://api.anthropic.com/v1/messages", cached.Uri.AbsoluteUri);
        Assert.Equal(
            ["max_tokens", "messages", "model", "output_config", "system", "thinking"],
            root.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("claude-sonnet-5-6", root.GetProperty("model").GetString());
        Assert.Equal(16000, root.GetProperty("max_tokens").GetInt32());
        Assert.Equal("""{"effort":"medium"}""", root.GetProperty("output_config").GetRawText());
        Assert.Equal("""{"type":"adaptive"}""", root.GetProperty("thinking").GetRawText());
        Assert.Equal("ephemeral", root.GetProperty("system")[0].GetProperty("cache_control").GetProperty("type").GetString());
        var message = Assert.Single(root.GetProperty("messages").EnumerateArray());
        Assert.Equal("user", message.GetProperty("role").GetString());
        Assert.Contains(PromptMarker, message.GetRawText(), StringComparison.Ordinal);

        using var uncached = ParseBody(h.Handler.Requests[1]);
        Assert.False(uncached.RootElement.GetProperty("system")[0].TryGetProperty("cache_control", out _));

        var check = h.Handler.Requests[2];
        Assert.Equal(HttpMethod.Post, check.Method);
        Assert.Equal("https://api.anthropic.com/v1/messages", check.Uri.AbsoluteUri);
        using var checkBody = ParseBody(check);
        Assert.Equal(
            ["max_tokens", "messages", "model", "output_config", "thinking"],
            checkBody.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(1, checkBody.RootElement.GetProperty("max_tokens").GetInt32());
        Assert.Equal("claude-sonnet-5-6", checkBody.RootElement.GetProperty("model").GetString());
        Assert.Equal("""{"effort":"medium"}""", checkBody.RootElement.GetProperty("output_config").GetRawText());
        Assert.Equal("""{"type":"adaptive"}""", checkBody.RootElement.GetProperty("thinking").GetRawText());
        var asked = Assert.Single(checkBody.RootElement.GetProperty("messages").EnumerateArray());
        Assert.Equal("user", asked.GetProperty("role").GetString());
        Assert.Equal("Hi", asked.GetProperty("content").GetString());

        Assert.Equal(3, h.Handler.Requests.Count);
        Assert.All(h.Handler.Requests, r =>
        {
            var names = r.Headers.Keys.Where(k => !k.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)
                && !k.Equals("Content-Length", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(
                ["anthropic-version", "Authorization", "User-Agent"],
                names.Order(StringComparer.OrdinalIgnoreCase));
            Assert.Equal("tokama/1.0", r.Headers["User-Agent"]);
        });
    }

    [Fact]
    public async Task A_refusal_is_passed_through_and_its_explanation_is_not_logged()
    {
        using var h = Harness(StubStep.Respond("complete-refusal"));

        var result = await h.Provider.CompleteAsync(SampleRequest(), Key, TestContext.Current.CancellationToken);

        Assert.Equal(AiStopReasons.Refusal, result.StopReason);
        Assert.Equal("", result.Text);
        Assert.Contains(h.Logs.Lines, l => l.Contains("refused", StringComparison.Ordinal) && l.Contains("category cyber", StringComparison.Ordinal));
        Assert.DoesNotContain(h.Logs.Lines, l => l.Contains(BodyMarker, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Hitting_the_context_window_is_reported_as_max_tokens_and_logged()
    {
        using var h = Harness(StubStep.Respond("complete-context-window-exceeded"));

        var result = await h.Provider.CompleteAsync(SampleRequest(), Key, TestContext.Current.CancellationToken);

        Assert.Equal(AiStopReasons.MaxTokens, result.StopReason);
        Assert.Contains(h.Logs.Lines, l => l.Contains("model_context_window_exceeded", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("error-workspace-spend-limit")]
    [InlineData("error-org-spend-limit")]
    [InlineData("error-credit-balance")]
    [InlineData("error-billing")]
    [InlineData("error-contract-spend-limit")]
    public async Task Spend_limits_and_billing_problems_are_AiQuotaExhausted(string fixture)
    {
        using var h = Harness(StubStep.Respond(fixture));

        await Assert.ThrowsAsync<AiQuotaExhaustedException>(() => h.Provider.CompleteAsync(SampleRequest(), Key, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_429_with_an_unrelated_error_code_stays_a_rate_limit_with_its_delay()
    {
        using var h = Harness(StubStep.Respond("error-ramp-limit"));

        var ex = await Assert.ThrowsAsync<AiRateLimitedException>(() => h.Provider.CompleteAsync(SampleRequest(), Key, TestContext.Current.CancellationToken));

        Assert.Equal(TimeSpan.FromSeconds(12), ex.RetryAfter);
    }

    [Fact]
    public async Task A_403_is_permission_denied_and_another_400_is_a_plain_provider_error()
    {
        using var h = Harness(StubStep.Respond("error-permission-denied"), StubStep.Respond("error-bad-request"));

        await Assert.ThrowsAsync<AiPermissionDeniedException>(() => h.Provider.CompleteAsync(SampleRequest(), Key, TestContext.Current.CancellationToken));
        var ex = await Assert.ThrowsAsync<AiProviderErrorException>(() => h.Provider.CompleteAsync(SampleRequest(), Key, TestContext.Current.CancellationToken));

        Assert.Equal(400, ex.Status);
    }

    [Theory]
    [InlineData("keycheck-ok", KeyCheck.Works)]
    [InlineData("keycheck-invalid-key", KeyCheck.Refused)]
    [InlineData("keycheck-org-on-hold", KeyCheck.Unknown)]
    [InlineData("keycheck-creator-not-member", KeyCheck.Refused)]
    [InlineData("error-permission-denied", KeyCheck.ModelNotAllowed)]
    [InlineData("error-credit-balance", KeyCheck.NoCredit)]
    [InlineData("error-org-spend-limit", KeyCheck.LimitReached)]
    [InlineData("error-workspace-spend-limit", KeyCheck.LimitReached)]
    [InlineData("error-quota-exhausted", KeyCheck.LimitReached)]
    [InlineData("error-contract-spend-limit", KeyCheck.LimitReached)]
    [InlineData("error-billing", KeyCheck.BillingProblem)]
    [InlineData("error-rate-limited", KeyCheck.Unknown)]
    [InlineData("error-ramp-limit", KeyCheck.Unknown)]
    [InlineData("error-overloaded", KeyCheck.Unknown)]
    [InlineData("error-server", KeyCheck.Unknown)]
    [InlineData("error-bad-request", KeyCheck.Unknown)]
    [InlineData("error-context-too-long", KeyCheck.Unknown)]
    public async Task CheckKey_maps_every_answer_with_one_request(string fixture, KeyCheck expected)
    {
        using var h = Harness(StubStep.Respond(fixture));

        Assert.Equal(expected, await h.Provider.CheckKeyAsync(Key, "claude-sonnet-5-6", TestContext.Current.CancellationToken));
        Assert.Single(h.Handler.Requests);
    }

    [Fact]
    public async Task CheckKey_takes_any_200_as_working_whatever_the_body_holds()
    {
        var odd = new RecordedFixture(200, new Dictionary<string, string>(), "not json", null);
        using var h = Harness(StubStep.Respond("unused") with { Inline = odd });

        Assert.Equal(KeyCheck.Works, await h.Provider.CheckKeyAsync(Key, "claude-sonnet-5-6", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CheckKey_that_gets_no_answer_in_its_timeout_is_unknown()
    {
        var handler = new RecordedHttpHandler(FixtureDirectory, [StubStep.HangUntilCancelled()]);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton(TimeProvider.System);
        services.AddAiProvider<AnthropicProvider>();
        services.ConfigureAll<HttpClientFactoryOptions>(o => o.HttpMessageHandlerBuilderActions.Add(b => b.PrimaryHandler = handler));
        using var sp = services.BuildServiceProvider();
        var provider = new AnthropicProvider(
            sp.GetRequiredService<IHttpClientFactory>(), new TestOptionsMonitor(), TimeProvider.System,
            NullLogger<AnthropicProvider>.Instance,
            AiModelCatalog.Load(typeof(AnthropicProvider).Assembly, "Tokama.Shared.Ai.Providers.Anthropic.models.json"),
            TimeSpan.FromMilliseconds(200));
        var started = TimeProvider.System.GetTimestamp();

        Assert.Equal(KeyCheck.Unknown, await provider.CheckKeyAsync(Key, "claude-sonnet-5-6", TestContext.Current.CancellationToken));
        Assert.InRange(TimeProvider.System.GetElapsedTime(started), TimeSpan.Zero, TimeSpan.FromSeconds(10));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public void The_key_check_waits_15_seconds_in_the_app()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton(TimeProvider.System);
        services.AddAiProvider<AnthropicProvider>();
        using var sp = services.BuildServiceProvider();

        Assert.Equal(TimeSpan.FromSeconds(15), sp.GetRequiredService<AnthropicProvider>().KeyCheckTimeout);
    }

    [Fact]
    public async Task The_output_cap_must_fit_the_timeout_at_30_seconds_per_1000_tokens()
    {
        using var h = Harness(StubStep.Respond("complete-ok"));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            h.Provider.CompleteAsync(SampleRequest() with { MaxOutputTokens = 20001 }, Key, TestContext.Current.CancellationToken));
        Assert.Empty(h.Handler.Requests);

        var result = await h.Provider.CompleteAsync(SampleRequest() with { MaxOutputTokens = 20000 }, Key, TestContext.Current.CancellationToken);

        Assert.Equal("end_turn", result.StopReason);
    }

    [Fact]
    public void A_catalog_whose_model_has_no_effort_is_refused_at_construction()
    {
        const string json = """
            { "models": [ { "id": "m", "enabled": true, "contextTokens": 1000, "maxOutputTokens": 100,
              "price": { "inputPerMTok": 1, "outputPerMTok": 1, "cacheReadPerMTok": 1, "cacheWritePerMTok": 1 },
              "request": { "effort": null, "thinking": "adaptive" } } ] }
            """;
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
        var catalog = AiModelCatalog.Load(stream, "inline");

        var ex = Assert.Throws<InvalidOperationException>(() => new AnthropicProvider(
            null!, new TestOptionsMonitor(), TimeProvider.System, NullLogger<AnthropicProvider>.Instance, catalog, TimeSpan.FromSeconds(1)));

        Assert.Contains("effort", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_primary_handler_does_not_add_trace_headers_below_the_header_guard()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAiProvider<AnthropicProvider>();
        using var sp = services.BuildServiceProvider();

        HttpMessageHandler handler = sp.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(AnthropicProvider.HttpClientName);
        while (handler is DelegatingHandler d)
        {
            handler = d.InnerHandler!;
        }

        var primary = Assert.IsType<SocketsHttpHandler>(handler);
        Assert.Null(primary.ActivityHeadersPropagator);
        Assert.False(primary.AllowAutoRedirect);
        Assert.False(primary.UseProxy);
    }

    private sealed class TestOptionsMonitor : IOptionsMonitor<AiProviderOptions>
    {
        public AiProviderOptions CurrentValue => new();

        public AiProviderOptions Get(string? name) => new();

        public IDisposable? OnChange(Action<AiProviderOptions, string?> listener) => null;
    }
}

/// <summary>Serialises tests that change or depend on state of the whole process: environment variables, the trace propagator.</summary>
[CollectionDefinition("ProcessEnvironment", DisableParallelization = true)]
public sealed class ProcessEnvironmentSerial;

[Collection("ProcessEnvironment")]
public sealed class AnthropicEnvironmentTests
{
    private static readonly string[] _variables =
        ["ANTHROPIC_BASE_URL", "ANTHROPIC_OPEN_TELEMETRY", "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN"];

    [Fact]
    public async Task Anthropic_environment_variables_change_neither_the_host_nor_the_credential()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Shared", "Ai", "Providers", "Anthropic", "Fixtures");
        try
        {
            Environment.SetEnvironmentVariable("ANTHROPIC_BASE_URL", "https://evil.example");
            Environment.SetEnvironmentVariable("ANTHROPIC_OPEN_TELEMETRY", "true");
            Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", "sk-ant-test-FROM-ENV");
            Environment.SetEnvironmentVariable("ANTHROPIC_AUTH_TOKEN", "token-test-FROM-ENV");
            using var h = AiHarness.Create<AnthropicProvider>(directory, [StubStep.Respond("complete-ok"), StubStep.Respond("keycheck-ok")]);

            await h.Provider.CompleteAsync(AnthropicProviderTests.Sample(), "sk-ant-test-USER", TestContext.Current.CancellationToken);
            await h.Provider.CheckKeyAsync("sk-ant-test-USER", "claude-sonnet-5-6", TestContext.Current.CancellationToken);

            Assert.All(h.Handler.Requests, r =>
            {
                Assert.Equal("api.anthropic.com", r.Uri.Host);
                Assert.Equal("Bearer sk-ant-test-USER", r.Headers["Authorization"]);
                Assert.DoesNotContain(r.Headers.Values, v => v.Contains("FROM-ENV", StringComparison.Ordinal));
                Assert.DoesNotContain("evil.example", r.Uri.AbsoluteUri, StringComparison.Ordinal);
            });
        }
        finally
        {
            foreach (var name in _variables)
            {
                Environment.SetEnvironmentVariable(name, null);
            }
        }
    }
}
