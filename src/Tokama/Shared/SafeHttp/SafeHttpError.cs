namespace Tokama.Shared.SafeHttp;

/// <summary>Why a fetch through <see cref="SafeHttpClient"/> failed.</summary>
public enum SafeHttpError
{
    /// <summary>A well-formed http(s) URL aimed somewhere disallowed: a blocked name, address or port.</summary>
    Blocked,

    /// <summary>The body is larger than <see cref="SafeRequestOptions.MaxBodyBytes"/>.</summary>
    TooLarge,

    /// <summary>The total time limit, or a connect time limit, ran out.</summary>
    Timeout,

    /// <summary>More than <see cref="SafeHttpClient.MaxRedirects"/> redirects.</summary>
    TooManyRedirects,

    /// <summary>Not an absolute http(s) URL, has user info, a bad host, or a redirect with a missing or bad Location.</summary>
    InvalidUrl,

    /// <summary>DNS, connect, TLS or transfer failed.</summary>
    Network,
}
