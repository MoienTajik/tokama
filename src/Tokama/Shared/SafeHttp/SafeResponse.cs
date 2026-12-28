using System.Net;

namespace Tokama.Shared.SafeHttp;

/// <summary>The result of a fetch. Failures are values, never exceptions (except caller cancellation).</summary>
public sealed record SafeResponse
{
    public SafeHttpError? Error { get; init; }

    /// <summary>Null whenever <see cref="Error"/> is set.</summary>
    public HttpStatusCode? StatusCode { get; init; }

    /// <summary>The last URL requested, or the URL that was refused.</summary>
    public required Uri FinalUrl { get; init; }

    /// <summary>Redirects followed.</summary>
    public int Redirects { get; init; }

    /// <summary>
    /// The address reached through the leading 301 and 308 redirects, or null when the first redirect was temporary or
    /// there was none. A caller may store it as the resource's new address.
    /// </summary>
    /// <remarks>Set on every response that has a status code, null on every failure. A caller decides whether the status is one it trusts.</remarks>
    public Uri? PermanentUrl { get; init; }

    public string? ETag { get; init; }

    public DateTimeOffset? LastModified { get; init; }

    public string? ContentType { get; init; }

    public TimeSpan? RetryAfter { get; init; }

    public string? CacheControl { get; init; }

    /// <summary>Empty on error and on 304.</summary>
    public ReadOnlyMemory<byte> Body { get; init; }

    public bool IsSuccess => Error is null && StatusCode is { } s && (int)s is >= 200 and < 300;
}
