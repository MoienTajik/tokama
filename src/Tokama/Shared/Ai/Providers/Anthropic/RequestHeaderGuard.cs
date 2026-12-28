namespace Tokama.Shared.Ai.Providers.Anthropic;

/// <summary>
/// The innermost handler: makes the request headers fixed. The SDK adds headers from the environment
/// (<c>ANTHROPIC_CUSTOM_HEADERS</c>, which can carry a beta header) and from its own defaults (<c>X-Stainless-*</c>).
/// Headers whose names are outside the allow-list (<c>Authorization</c>, <c>anthropic-version</c>, <c>User-Agent</c>)
/// are dropped. A custom line that names <c>Authorization</c>, <c>anthropic-version</c> or a content header does not
/// pass: it makes every call fail before anything is sent. It is the last handler before the <c>HttpClient</c>, not the last
/// thing before the wire: the primary handler still adds <c>Host</c>, <c>Accept-Encoding</c>, <c>Content-Type</c> and
/// <c>Content-Length</c>, and has its trace-header propagator switched off. One instance per call.
/// </summary>
internal sealed class RequestHeaderGuard : DelegatingHandler
{
    public const string ApiVersion = "2026-10-21";
    public const string UserAgent = "tokama/1.0";

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        foreach (var name in request.Headers.Select(h => h.Key).ToList())
        {
            if (!string.Equals(name, "Authorization", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(name, "anthropic-version", StringComparison.OrdinalIgnoreCase))
            {
                request.Headers.Remove(name);
            }
        }

        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);

        // Fixed messages that name the header and no value: the value is the key.
        if (!request.Headers.TryGetValues("Authorization", out var auth)
            || auth.ToList() is not [var bearer]
            || !bearer.StartsWith("Bearer ", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Unexpected Authorization header on an Anthropic request.");
        }

        if (!request.Headers.TryGetValues("anthropic-version", out var version)
            || version.ToList() is not [var only]
            || !string.Equals(only, ApiVersion, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Unexpected anthropic-version header on an Anthropic request.");
        }

        return base.SendAsync(request, cancellationToken);
    }
}
