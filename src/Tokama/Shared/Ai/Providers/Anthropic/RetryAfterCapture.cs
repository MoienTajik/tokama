namespace Tokama.Shared.Ai.Providers.Anthropic;

/// <summary>
/// Remembers the last response's <c>retry-after</c>, because the SDK's exceptions carry no headers. One instance per
/// call. It never reads request headers, so the key cannot pass through it.
/// </summary>
internal sealed class RetryAfterCapture(TimeProvider time) : DelegatingHandler
{
    public TimeSpan? RetryAfter { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var header = response.Headers.RetryAfter;
        if (header is not null)
        {
            var delay = header.Delta ?? (header.Date is { } date ? date - time.GetUtcNow() : null);
            RetryAfter = delay is { } d && d < TimeSpan.Zero ? TimeSpan.Zero : delay;
        }

        return response;
    }
}
