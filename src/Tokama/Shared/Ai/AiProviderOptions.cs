namespace Tokama.Shared.Ai;

/// <summary>
/// Per-provider settings, bound from <c>Ai:Providers:&lt;id&gt;</c> as named options keyed by provider id. There is
/// deliberately no base URL: every provider's endpoint is a constant in its adapter.
/// </summary>
public sealed class AiProviderOptions
{
    public static readonly TimeSpan MinTimeout = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan MaxTimeout = TimeSpan.FromMinutes(15);

    public bool Enabled { get; set; } = true;

    /// <summary>The whole call: one request, never retried. 1 second to 15 minutes.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(10);

    internal static bool IsValid(AiProviderOptions options) =>
        options.Timeout >= MinTimeout && options.Timeout <= MaxTimeout;
}
