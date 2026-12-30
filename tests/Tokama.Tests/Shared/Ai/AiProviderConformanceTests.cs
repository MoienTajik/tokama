using System.Text.Json;
using Tokama.Shared.Ai;

namespace Tokama.Tests.Shared.Ai;

/// <summary>
/// What every AI provider must do, checked against its recorded HTTP responses. A provider's test class inherits this,
/// names its fixture folder and supplies a sample request; the fixtures use the standard names below.
/// </summary>
public abstract class AiProviderConformanceTests<TProvider>
    where TProvider : class, IAiProvider, IAiProviderSetup
{
    protected const string Key = "sk-ant-test-SECRET123";
    protected const string BodyMarker = "BODY-MARKER-3f9c";
    protected const string PromptMarker = "PROMPT-MARKER-81d2";

    protected abstract string FixtureDirectory { get; }

    protected abstract string ExpectedBaseUri { get; }

    /// <summary>A valid request whose user text contains <see cref="PromptMarker"/>.</summary>
    protected abstract AiRequest SampleRequest();

    /// <summary>The credential a request carries, wherever this provider puts it.</summary>
    protected abstract string? ReadCredential(RecordedRequest request);

    /// <summary>Error fixtures this provider adds to the leak test.</summary>
    protected virtual IEnumerable<string> ExtraLeakFixtures => [];

    /// <summary>Key-check failure fixtures this provider adds to the leak test.</summary>
    protected virtual IEnumerable<string> ExtraKeyCheckLeakFixtures => [];

    protected AiHarness<TProvider> Harness(params StubStep[] steps) => AiHarness.Create<TProvider>(FixtureDirectory, steps);

    protected AiHarness<TProvider> Harness(IReadOnlyDictionary<string, string?> settings, params StubStep[] steps) =>
        AiHarness.Create<TProvider>(FixtureDirectory, steps, settings);

    [Fact]
    public async Task Complete_returns_the_text_stop_reason_and_every_usage_field()
    {
        using var h = Harness(StubStep.Respond("complete-ok"));
        var expect = RecordedFixture.Load(FixtureDirectory, "complete-ok").Expect!.Value;

        var result = await h.Provider.CompleteAsync(SampleRequest(), Key, TestContext.Current.CancellationToken);

        var usage = expect.GetProperty("usage").EnumerateArray().Select(u => u.GetInt32()).ToArray();
        Assert.Equal(expect.GetProperty("text").GetString(), result.Text);
        Assert.Equal(expect.GetProperty("stopReason").GetString(), result.StopReason);
        Assert.Equal(new AiUsage(usage[0], usage[1], usage[2], usage[3]), result.Usage);
    }

    [Fact]
    public async Task Complete_surfaces_a_truncated_answer_as_max_tokens()
    {
        using var h = Harness(StubStep.Respond("complete-max-tokens"));

        var result = await h.Provider.CompleteAsync(SampleRequest(), Key, TestContext.Current.CancellationToken);

        Assert.Equal(AiStopReasons.MaxTokens, result.StopReason);
    }

    [Theory]
    [InlineData("error-invalid-key", typeof(AiInvalidKeyException))]
    [InlineData("error-rate-limited", typeof(AiRateLimitedException))]
    [InlineData("error-quota-exhausted", typeof(AiQuotaExhaustedException))]
    [InlineData("error-overloaded", typeof(AiOverloadedException))]
    [InlineData("error-context-too-long", typeof(AiContextTooLongException))]
    [InlineData("error-server", typeof(AiProviderErrorException))]
    public async Task Complete_maps_provider_errors(string fixture, Type expected)
    {
        using var h = Harness(StubStep.Respond(fixture));

        var ex = await Assert.ThrowsAnyAsync<AiException>(() => h.Provider.CompleteAsync(SampleRequest(), Key, TestContext.Current.CancellationToken));

        Assert.IsType(expected, ex);
        Assert.Single(h.Handler.Requests);
        Assert.Equal(h.Provider.Id, ex.ProviderId);
        if (ex is AiRateLimitedException limited)
        {
            Assert.Equal(TimeSpan.FromSeconds(7), limited.RetryAfter);
        }

        if (ex is AiProviderErrorException error)
        {
            Assert.Equal(500, error.Status);
        }
    }

    [Fact]
    public async Task Complete_maps_a_network_failure_to_a_provider_error_without_a_status()
    {
        using var h = Harness(StubStep.NetworkFailure());

        var ex = await Assert.ThrowsAsync<AiProviderErrorException>(() => h.Provider.CompleteAsync(SampleRequest(), Key, TestContext.Current.CancellationToken));

        Assert.Null(ex.Status);
        Assert.Single(h.Handler.Requests);
    }

    [Fact]
    public async Task Neither_the_key_nor_a_body_nor_the_prompt_reaches_an_exception_or_a_log()
    {
        string[] fixtures = ["error-invalid-key", "error-rate-limited", "error-quota-exhausted", "error-overloaded", "error-context-too-long",
            "error-server", .. ExtraLeakFixtures];
        var steps = fixtures.Select(StubStep.Respond).Append(StubStep.NetworkFailure()).Append(StubStep.Respond("complete-ok")).ToArray();
        using var h = Harness(steps);
        var texts = new List<string> { SampleRequest().ToString() };

        foreach (var _ in steps)
        {
            try
            {
                await h.Provider.CompleteAsync(SampleRequest(), Key, TestContext.Current.CancellationToken);
            }
            catch (AiException ex)
            {
                Assert.Null(ex.InnerException);
                texts.Add(ex.ToString());
            }
        }

        foreach (var text in texts.Concat(h.Logs.Lines))
        {
            Assert.DoesNotContain(Key, text, StringComparison.Ordinal);
            Assert.DoesNotContain(BodyMarker, text, StringComparison.Ordinal);
            Assert.DoesNotContain(PromptMarker, text, StringComparison.Ordinal);
        }

        Assert.NotEmpty(h.Logs.Lines);
        Assert.DoesNotContain(h.Logs.Categories, c => c.StartsWith("System.Net.Http.HttpClient", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Neither_the_key_nor_a_body_reaches_a_log_when_a_key_check_fails()
    {
        string[] fixtures = ["keycheck-invalid-key", "error-server", .. ExtraKeyCheckLeakFixtures];
        var steps = fixtures.Select(StubStep.Respond).Append(StubStep.NetworkFailure()).ToArray();
        using var h = Harness(steps);

        foreach (var _ in steps)
        {
            await h.Provider.CheckKeyAsync(Key, SampleRequest().ModelId, TestContext.Current.CancellationToken);
        }

        Assert.NotEmpty(h.Logs.Lines);
        foreach (var line in h.Logs.Lines)
        {
            Assert.DoesNotContain(Key, line, StringComparison.Ordinal);
            Assert.DoesNotContain(BodyMarker, line, StringComparison.Ordinal);
            Assert.DoesNotContain(PromptMarker, line, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(h.Logs.Categories, c => c.StartsWith("System.Net.Http.HttpClient", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_error_fixture_carries_the_body_marker_so_the_leak_tests_can_catch_an_echo()
    {
        foreach (var file in Directory.EnumerateFiles(FixtureDirectory, "*.json"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (RecordedFixture.Load(FixtureDirectory, name).Status >= 400)
            {
                Assert.Contains(BodyMarker, File.ReadAllText(file), StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task Every_request_goes_to_the_fixed_https_endpoint()
    {
        using var h = Harness(StubStep.Respond("complete-ok"), StubStep.Respond("keycheck-ok"));

        await h.Provider.CompleteAsync(SampleRequest(), Key, TestContext.Current.CancellationToken);
        await h.Provider.CheckKeyAsync(Key, SampleRequest().ModelId, TestContext.Current.CancellationToken);

        Assert.Equal(2, h.Handler.Requests.Count);
        Assert.All(h.Handler.Requests, r =>
        {
            Assert.Equal("https", r.Uri.Scheme);
            Assert.StartsWith(ExpectedBaseUri, r.Uri.AbsoluteUri, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task The_key_is_the_credential_and_appears_in_no_other_header()
    {
        using var h = Harness(StubStep.Respond("complete-ok"), StubStep.Respond("keycheck-ok"));

        await h.Provider.CompleteAsync(SampleRequest(), Key, TestContext.Current.CancellationToken);
        await h.Provider.CheckKeyAsync(Key, SampleRequest().ModelId, TestContext.Current.CancellationToken);

        Assert.All(h.Handler.Requests, r =>
        {
            Assert.Equal(Key, ReadCredential(r));
            Assert.Single(r.Headers, header => header.Value.Contains(Key, StringComparison.Ordinal));
            Assert.DoesNotContain(Key, r.Body, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Concurrent_calls_each_send_only_their_own_key()
    {
        using var h = Harness(StubStep.Respond("complete-ok"));
        const string keyA = "sk-ant-test-AAA";
        const string keyB = "sk-ant-test-BBB";

        await Task.WhenAll(
            Enumerable.Range(0, 8).Select(i => h.Provider.CompleteAsync(SampleRequest(), i % 2 == 0 ? keyA : keyB, TestContext.Current.CancellationToken)));

        var credentials = h.Handler.Requests.Select(ReadCredential).ToList();
        Assert.Equal(4, credentials.Count(c => c == keyA));
        Assert.Equal(4, credentials.Count(c => c == keyB));
        Assert.All(h.Handler.Requests, r =>
        {
            var carried = new[] { keyA, keyB }.Count(k => r.Headers.Values.Any(v => v.Contains(k, StringComparison.Ordinal)));
            Assert.Equal(1, carried);
        });
    }

    [Fact]
    public async Task A_call_that_outlasts_the_timeout_is_an_AiTimeout()
    {
        using var h = Harness(
            new Dictionary<string, string?> { [$"Ai:Providers:{TProvider.ProviderId}:Timeout"] = "00:00:01" },
            StubStep.HangUntilCancelled());

        await Assert.ThrowsAsync<AiTimeoutException>(() =>
            h.Provider.CompleteAsync(SampleRequest() with { MaxOutputTokens = 30 }, Key, TestContext.Current.CancellationToken));
        Assert.Single(h.Handler.Requests);
    }

    [Fact]
    public async Task A_cancelled_caller_gets_OperationCanceledException_not_an_AiException()
    {
        using var h = Harness(StubStep.HangUntilCancelled());
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var call = h.Provider.CompleteAsync(SampleRequest(), Key, cts.Token);

        await cts.CancelAsync();

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => call);
        Assert.IsAssignableFrom<OperationCanceledException>(ex);
    }

    [Theory]
    [InlineData("keycheck-ok", KeyCheck.Works)]
    [InlineData("keycheck-invalid-key", KeyCheck.Refused)]
    [InlineData("error-server", KeyCheck.Unknown)]
    public async Task CheckKey_maps_the_answer(string fixture, KeyCheck expected)
    {
        using var h = Harness(StubStep.Respond(fixture));

        Assert.Equal(expected, await h.Provider.CheckKeyAsync(Key, SampleRequest().ModelId, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CheckKey_maps_a_network_failure_to_unknown()
    {
        using var h = Harness(StubStep.NetworkFailure());

        Assert.Equal(KeyCheck.Unknown, await h.Provider.CheckKeyAsync(Key, SampleRequest().ModelId, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CheckKey_of_a_blank_key_is_refused_without_a_request()
    {
        using var h = Harness(StubStep.Respond("keycheck-ok"));

        Assert.Equal(KeyCheck.Refused, await h.Provider.CheckKeyAsync("  ", SampleRequest().ModelId, TestContext.Current.CancellationToken));
        Assert.Empty(h.Handler.Requests);
    }

    [Fact]
    public async Task A_blank_key_or_unknown_model_is_rejected_before_any_request()
    {
        using var h = Harness(StubStep.Respond("complete-ok"));

        await Assert.ThrowsAsync<ArgumentException>(() => h.Provider.CompleteAsync(SampleRequest(), " ", TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            h.Provider.CompleteAsync(SampleRequest() with { ModelId = "no-such-model" }, Key, TestContext.Current.CancellationToken));
        Assert.Empty(h.Handler.Requests);
    }

    protected static JsonDocument ParseBody(RecordedRequest request) => JsonDocument.Parse(request.Body);
}
