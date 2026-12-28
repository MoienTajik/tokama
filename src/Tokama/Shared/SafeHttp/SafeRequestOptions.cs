namespace Tokama.Shared.SafeHttp;

/// <summary>Per-call limits and headers for <see cref="SafeHttpClient.GetAsync"/>.</summary>
public sealed record SafeRequestOptions
{
    /// <summary>Total time: every hop and the body read.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Largest body, counted after decompression.</summary>
    public long MaxBodyBytes { get; init; } = 5 * 1024 * 1024;

    /// <summary>The Accept header; null sends <c>*/*</c>.</summary>
    public string? Accept { get; init; }

    /// <summary>An ETag from an earlier <see cref="SafeResponse"/>.</summary>
    public string? IfNoneMatch { get; init; }

    public DateTimeOffset? IfModifiedSince { get; init; }

    /// <summary>
    /// The host and port on the own network that this one feed may be read from, because the owner typed its address and
    /// allowed it. It holds until the first redirect to another host or port, and does not come back. Only the add form
    /// and the feed fetcher set it (<c>HomeHostUseTests</c>): never for a page, an icon or anything else a feed names.
    /// </summary>
    public HomeHost? Home { get; init; }

    /// <summary>
    /// Asked right before the request of each redirect target that passed the URL rules; false ends the call with
    /// <see cref="SafeHttpError.Blocked"/>, and the target gets no request. Null follows every redirect.
    /// </summary>
    public Func<Uri, bool>? Follow { get; init; }
}
