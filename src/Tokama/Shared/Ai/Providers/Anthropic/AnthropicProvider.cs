using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Tokama.Shared.Ai.Providers.Anthropic;

/// <summary>
/// Claude through the official SDK, over our own <c>HttpClient</c>. The key arrives per call and lives only in a
/// per-call client. Every failure leaves as an <see cref="AiException"/> with a fixed message and no inner exception:
/// the SDK's exception messages hold the response body.
/// </summary>
public sealed partial class AnthropicProvider : IAiProvider, IAiProviderSetup
{
    public const string HttpClientName = "ai.anthropic";

    private const string _endpoint = "https://api.anthropic.com";
    private const string _catalogResource = "Tokama.Shared.Ai.Providers.Anthropic.models.json";
    private static readonly TimeSpan _defaultKeyCheckTimeout = TimeSpan.FromSeconds(15);

    private static readonly string[] _efforts = ["low", "medium", "high", "xhigh", "max"];

    [GeneratedRegex("^[a-z_]{1,60}$")]
    private static partial Regex SafeCode();

    [GeneratedRegex("^[A-Za-z0-9_-]{1,80}$")]
    private static partial Regex SafeRequestId();

    private readonly IHttpClientFactory _http;
    private readonly IOptionsMonitor<AiProviderOptions> _options;
    internal TimeSpan KeyCheckTimeout { get; }

    private readonly TimeProvider _time;
    private readonly ILogger<AnthropicProvider> _logger;
    private readonly Dictionary<string, Effort> _requestSettings = new(StringComparer.Ordinal);

    public AnthropicProvider(
        IHttpClientFactory http, IOptionsMonitor<AiProviderOptions> options, TimeProvider time, ILogger<AnthropicProvider> logger)
        : this(http, options, time, logger, AiModelCatalog.Load(typeof(AnthropicProvider).Assembly, _catalogResource), _defaultKeyCheckTimeout)
    {
    }

    internal AnthropicProvider(
        IHttpClientFactory http, IOptionsMonitor<AiProviderOptions> options, TimeProvider time, ILogger<AnthropicProvider> logger,
        AiModelCatalog.CatalogLoad catalog, TimeSpan keyCheckTimeout)
    {
        KeyCheckTimeout = keyCheckTimeout;
        _http = http;
        _options = options;
        _time = time;
        _logger = logger;
        Models = catalog.Models;
        foreach (var model in catalog.Models)
        {
            _requestSettings[model.Id] = ReadRequestSettings(model.Id, catalog.Request[model.Id]);
        }
    }

    public static string ProviderId => "anthropic";

    public string Id => ProviderId;

    public IReadOnlyList<AiModel> Models { get; }

    public static void AddProviderServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddHttpClient(HttpClientName)
            .ConfigureHttpClient(c => c.Timeout = Timeout.InfiniteTimeSpan) // the SDK's Timeout applies instead
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false,
                ActivityHeadersPropagator = null, // else traceparent, tracestate and baggage (from the browser request) pass below the header guard
                AutomaticDecompression = DecompressionMethods.All,
                ConnectTimeout = TimeSpan.FromSeconds(10),
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                ConnectCallback = TcpKeepAliveConnect.ConnectAsync,
            })
            .RemoveAllLoggers(); // the factory's own request logging stays off for this client
    }

    public async Task<AiResult> CompleteAsync(AiRequest request, string apiKey, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var options = _options.Get(ProviderId);
        var model = Validate(request, apiKey, options);
        var effort = _requestSettings[model.Id];

        var parameters = new MessageCreateParams
        {
            Model = request.ModelId,
            MaxTokens = request.MaxOutputTokens,
            Messages = [new UserMessageParam { Content = request.User }],
            OutputConfig = new OutputConfig { Effort = effort },
            Thinking = new ThinkingConfigAdaptive(),
        };
        if (request.System.Length > 0)
        {
            parameters = parameters with
            {
                System = new List<TextBlockParam>
                {
                    request.Hints.CacheableSystemPrompt
                        ? new TextBlockParam { Text = request.System, CacheControl = new CacheControlEphemeral() }
                        : new TextBlockParam { Text = request.System },
                },
            };
        }

        var capture = new RetryAfterCapture(_time);
        var started = _time.GetTimestamp();
        try
        {
            using var client = CreateClient(apiKey, capture, options.Timeout);
            var message = await client.Messages.Create(parameters, ct).ConfigureAwait(false);
            var result = ToResult(message, model.Id);
            var elapsedMs = (long)_time.GetElapsedTime(started).TotalMilliseconds;
            LogCompleted(model.Id, result.StopReason, result.Usage.InputTokens, result.Usage.OutputTokens,
                result.Usage.CacheReadTokens, result.Usage.CacheWriteTokens, elapsedMs);
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            throw Translate(e, capture, model.Id);
        }
    }

    public async Task<KeyCheck> CheckKeyAsync(string apiKey, string modelId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return KeyCheck.Refused;
        }

        if (!_requestSettings.TryGetValue(modelId, out var effort))
        {
            throw new ArgumentException($"Unknown model '{modelId}'.", nameof(modelId));
        }

        // A digest's settings, with one token of output: it costs next to nothing.
        var parameters = new MessageCreateParams
        {
            Model = modelId,
            MaxTokens = 1,
            Messages = [new UserMessageParam { Content = "Hi" }],
            OutputConfig = new OutputConfig { Effort = effort },
            Thinking = new ThinkingConfigAdaptive(),
        };

        var capture = new RetryAfterCapture(_time);
        KeyCheck outcome;
        try
        {
            using var client = CreateClient(apiKey, capture, KeyCheckTimeout);

            // The raw response: any 200 means the key works, whatever the body holds.
            using var response = await client.Messages.WithRawResponse.Create(parameters, ct).ConfigureAwait(false);
            outcome = KeyCheck.Works;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (AnthropicApiException e)
        {
            var status = (int)e.StatusCode;
            var (type, apiMessage, code) = Details(e);
            outcome = status switch
            {
                401 => KeyCheck.Refused,
                400 when code is "claude_code_key_creator_not_member" => KeyCheck.Refused,
                403 => KeyCheck.ModelNotAllowed,
                _ => PaymentProblem(status, type, apiMessage, code) ?? KeyCheck.Unknown,
            };
            LogKeyCheckFailed(status, code ?? "none", SafeId(e.RequestID));
        }
        catch (Exception e)
        {
            outcome = KeyCheck.Unknown;
            LogKeyCheckUnreachable(e.GetType().Name);
        }

        LogKeyChecked(outcome);
        return outcome;
    }

    private AiModel Validate(AiRequest request, string apiKey, AiProviderOptions options)
    {
        // Before any client exists, so a blank key can never fall back to credentials from the environment.
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ArgumentException("The API key is empty.", nameof(apiKey));
        }

        var model = Models.FirstOrDefault(m => string.Equals(m.Id, request.ModelId, StringComparison.Ordinal))
            ?? throw new ArgumentException($"Unknown model '{request.ModelId}'.", nameof(request));
        if (string.IsNullOrEmpty(request.User))
        {
            throw new ArgumentException("The user message is empty.", nameof(request));
        }

        if (request.MaxOutputTokens < 1 || request.MaxOutputTokens > model.MaxOutputTokens)
        {
            throw new ArgumentException($"MaxOutputTokens must be 1 to {model.MaxOutputTokens} for '{model.Id}'.", nameof(request));
        }

        // One non-streaming request must finish inside the timeout, at the SDK's own rate of 30 s per 1,000 tokens.
        var limit = (long)(options.Timeout.TotalSeconds * 1000 / 30);
        if (request.MaxOutputTokens > limit)
        {
            throw new ArgumentException($"MaxOutputTokens must be at most {limit} for a {options.Timeout} timeout.", nameof(request));
        }

        return model;
    }

    private AnthropicClient CreateClient(string apiKey, RetryAfterCapture capture, TimeSpan timeout) => new()
    {
        HttpClient = _http.CreateClient(HttpClientName), // disposing it does not dispose the pooled handler
        Handlers = [capture, new RequestHeaderGuard()], // the guard is innermost: it sees what goes on the wire
        BaseUrl = _endpoint,        // never ANTHROPIC_BASE_URL
        ApiKey = apiKey,           // never the environment, a profile or federation
        MaxRetries = 0,            // one request per call; the caller decides what to retry
        Timeout = timeout,         // explicit: skips the SDK's max-tokens heuristic
        OpenTelemetry = false,     // never ANTHROPIC_OPEN_TELEMETRY* (can capture prompt content)
    };

    private AiResult ToResult(Message message, string modelId)
    {
        var text = string.Concat(message.Content
            .Select(block => block.TryPickText(out var t) ? t.Text : "")
            .ToList());
        var raw = message.StopReason?.Raw() ?? "";
        var usage = new AiUsage(
            checked((int)message.Usage.InputTokens),
            checked((int)message.Usage.OutputTokens),
            checked((int)(message.Usage.CacheReadInputTokens ?? 0)),
            checked((int)(message.Usage.CacheCreationInputTokens ?? 0)));

        if (raw == "refusal")
        {
            var category = message.StopDetails?.Category?.Raw();
            LogRefusal(modelId, SafeCodeOrNull(category) ?? "other");
        }
        else if (raw == "model_context_window_exceeded")
        {
            LogContextWindowExceeded(modelId, raw, usage.InputTokens, usage.OutputTokens, usage.CacheReadTokens, usage.CacheWriteTokens);
            raw = AiStopReasons.MaxTokens;
        }

        return new AiResult(text, raw, usage);
    }

    /// <summary>Logs the failure (never the exception: its text holds the body) and returns the error to throw.</summary>
    private AiException Translate(Exception e, RetryAfterCapture capture, string modelId)
    {
        switch (e)
        {
            case AnthropicApiException api:
                var status = (int)api.StatusCode;
                var (type, apiMessage, code) = Details(api);
                LogCallFailed(modelId, status, code ?? "none", SafeId(api.RequestID));
                return MapStatus(status, type, apiMessage, code, capture.RetryAfter);
            case AnthropicInvalidDataException:
                LogCallFailed(modelId, 200, "invalid_data", "none");
                return new AiProviderErrorException(ProviderId, 200);
            case AnthropicIOException:
                LogCallUnreachable(modelId, "io");
                return new AiProviderErrorException(ProviderId, null);
            case OperationCanceledException:
                LogCallUnreachable(modelId, "timeout");
                return new AiTimeoutException(ProviderId);
            default:
                LogCallUnreachable(modelId, e.GetType().Name);
                return new AiProviderErrorException(ProviderId, null);
        }
    }

    /// <summary>What the response says about the failure. The message is only for matching: never log or keep it.</summary>
    private static (string? Type, string? Message, string? Code) Details(AnthropicApiException e) =>
        e is AnthropicServiceException service
            ? (service.Type?.Raw(), service.ApiMessage, SafeCodeOrNull(service.ErrorCode))
            : (null, null, null);

    /// <summary>Why the account can't pay for the request, or null when the answer does not say so.</summary>
    private static KeyCheck? PaymentProblem(int status, string? type, string? message, string? code)
    {
        if (status == 402)
        {
            return KeyCheck.BillingProblem;
        }

        if (status == 429 && code is "enforced_spend_limit_reached" or "contract_spend_limit_reached")
        {
            return KeyCheck.LimitReached;
        }

        if (status == 400 && type == "invalid_request_error" && message is not null)
        {
            if (message.StartsWith("Your credit balance is too low", StringComparison.OrdinalIgnoreCase))
            {
                return KeyCheck.NoCredit;
            }

            if (message.StartsWith("You have reached your specified API usage limits", StringComparison.OrdinalIgnoreCase)
                || message.StartsWith("You have reached your specified workspace API usage limits", StringComparison.OrdinalIgnoreCase))
            {
                return KeyCheck.LimitReached;
            }
        }

        return null;
    }

    private static AiException MapStatus(int status, string? type, string? message, string? code, TimeSpan? retryAfter)
    {
        // First match wins: the order of the checks decides which error it is.
        if (status == 401)
        {
            return new AiInvalidKeyException(ProviderId);
        }

        if (PaymentProblem(status, type, message, code) is not null)
        {
            return new AiQuotaExhaustedException(ProviderId);
        }

        if (status == 403)
        {
            return new AiPermissionDeniedException(ProviderId);
        }

        if (status == 429)
        {
            return new AiRateLimitedException(ProviderId, retryAfter);
        }

        if (status == 529 || type == "overloaded_error")
        {
            return new AiOverloadedException(ProviderId);
        }

        // No error code exists for this (API errors + SDK 13.23.0, checked 2026-12-21). The phrase is the one the
        // docs quote: https://platform.claude.com/docs/en/build-with-claude/context-windows#context-window-overflow-behavior
        // If it is reworded, this falls through to AiProviderErrorException(400). The prompt budget prevents the case, so this is a backstop.
        if (status == 400 && type == "invalid_request_error" && message is not null
            && message.Contains("prompt is too long", StringComparison.OrdinalIgnoreCase))
        {
            return new AiContextTooLongException(ProviderId);
        }

        return new AiProviderErrorException(ProviderId, status);
    }

    private static Effort ReadRequestSettings(string modelId, IReadOnlyDictionary<string, JsonElement> request)
    {
        var effort = ReadString(request, "effort");
        var thinking = ReadString(request, "thinking");
        if (effort is null || thinking is null)
        {
            throw new InvalidOperationException($"Model '{modelId}': request.effort and request.thinking must both be set; no API default is relied on.");
        }

        if (thinking != "adaptive")
        {
            throw new InvalidOperationException($"Model '{modelId}': request.thinking must be 'adaptive'.");
        }

        if (!_efforts.Contains(effort, StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"Model '{modelId}': request.effort must be one of {string.Join(", ", _efforts)}.");
        }

        return ParseEffort(effort);
    }

    private static string? ReadString(IReadOnlyDictionary<string, JsonElement> request, string name) =>
        request.TryGetValue(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static Effort ParseEffort(string name) => name switch
    {
        "low" => Effort.Low,
        "medium" => Effort.Medium,
        "high" => Effort.High,
        "xhigh" => Effort.Xhigh,
        _ => Effort.Max,
    };

    private static string? SafeCodeOrNull(string? value) => value is not null && SafeCode().IsMatch(value) ? value : null;

    private static string SafeId(string? value) => value is not null && SafeRequestId().IsMatch(value) ? value : "none";

    [LoggerMessage(Level = LogLevel.Debug, Message = "AI call to anthropic done: model {Model}, stop {StopReason}, tokens in {Input} out {Output} cache read {CacheRead} cache write {CacheWrite}, {ElapsedMs} ms")]
    private partial void LogCompleted(string model, string stopReason, int input, int output, int cacheRead, int cacheWrite, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "AI call to anthropic failed: model {Model}, status {Status}, error code {ErrorCode}, request id {RequestId}")]
    private partial void LogCallFailed(string model, int status, string errorCode, string requestId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "AI call to anthropic failed without a response: model {Model}, cause {Cause}")]
    private partial void LogCallUnreachable(string model, string cause);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Anthropic refused the request: model {Model}, category {Category}")]
    private partial void LogRefusal(string model, string category);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Anthropic stopped at the context window: model {Model}, stop {StopReason}, tokens in {Input} out {Output} cache read {CacheRead} cache write {CacheWrite}")]
    private partial void LogContextWindowExceeded(string model, string stopReason, int input, int output, int cacheRead, int cacheWrite);

    [LoggerMessage(Level = LogLevel.Information, Message = "Anthropic key check: {Outcome}")]
    private partial void LogKeyChecked(KeyCheck outcome);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Anthropic key check got status {Status}, error code {ErrorCode}, request id {RequestId}")]
    private partial void LogKeyCheckFailed(int status, string errorCode, string requestId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Anthropic key check got no response: cause {Cause}")]
    private partial void LogKeyCheckUnreachable(string cause);
}
