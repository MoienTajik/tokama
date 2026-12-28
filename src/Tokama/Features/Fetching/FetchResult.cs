using Tokama.Shared.SafeHttp;

namespace Tokama.Features.Fetching;

/// <summary>A row of <c>feeds</c> as the fetch needs it.</summary>
internal sealed record FeedRow(long Id, string Url, string? Etag, string? LastModified)
{
    /// <summary>The permission to read this feed from the owner's own network; null for every other feed.</summary>
    public HomeHost? Home { get; init; }
}

internal enum FetchKind
{
    /// <summary>A 2xx whose body parsed as a feed.</summary>
    Fetched,

    NotModified,

    /// <summary>HTTP 410.</summary>
    Gone,

    Error,
}

/// <summary>The error kinds stored in <c>feeds.last_error_kind</c>. Never raw error text.</summary>
internal static class ErrorKinds
{
    public const string Parse = "parse";

    /// <summary>Tokama's own code or database refused this feed. Never written for anything the site did.</summary>
    public const string Internal = "internal";

    public const string Gone = "http_410";

    /// <summary>A feed merged into another by a permanent redirect, whether the hop was a 301 or a 308.</summary>
    public const string Merged = "http_301";

    public static string Http(int status) => $"http_{status}";
}

/// <summary>What one fetch found. <see cref="Now"/> is the one time every column of this fetch's save uses.</summary>
internal sealed record FetchResult(FetchKind Kind, DateTimeOffset Now)
{
    public int? StatusCode { get; init; }

    /// <summary>Set when <see cref="Kind"/> is <see cref="FetchKind.Error"/>.</summary>
    public string? ErrorKind { get; init; }

    public string? Etag { get; init; }

    public string? LastModified { get; init; }

    public TimeSpan? MaxAge { get; init; }

    public TimeSpan? RetryAfter { get; init; }

    /// <summary>Only on <see cref="FetchKind.Fetched"/> and <see cref="FetchKind.NotModified"/>.</summary>
    public Uri? PermanentUrl { get; init; }

    public string? Title { get; init; }

    public string? SiteUrl { get; init; }

    public IReadOnlyList<NewItem> Items { get; init; } = [];

    public TimeSpan Duration { get; init; }

    public static FetchResult Failed(string kind, DateTimeOffset now) => new(FetchKind.Error, now) { ErrorKind = kind };
}

internal enum SaveKind
{
    Saved,

    /// <summary>The lease had expired: another worker may own the row now. Nothing was written.</summary>
    Discarded,

    /// <summary>A permanent redirect led to a feed that exists: followers moved and this feed is <c>gone</c>.</summary>
    Merged,
}

internal readonly record struct SaveOutcome(SaveKind Kind, int NewItems = 0, long? TargetFeedId = null);
