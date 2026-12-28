using System.Globalization;
using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tokama.Shared.Feeds;
using Tokama.Shared.SafeHttp;
using Tokama.Shared.Text;

namespace Tokama.Features.Fetching;

/// <summary>The parser, as a seam: tests replace it to make one feed throw.</summary>
internal delegate ParsedFeed? FeedParse(ReadOnlyMemory<byte> body, string? contentType, Uri? baseUrl);

/// <summary>One feed, from request to <see cref="FetchResult"/>. No database access.</summary>
internal sealed class FeedFetcher(
    SafeHttpClient http,
    FeedParse parse,
    TimeProvider time,
    IOptions<FetchingOptions> options,
    ILogger<FeedFetcher> logger)
{
    private const string _accept =
        "application/rss+xml, application/atom+xml, application/feed+json, application/xml;q=0.9, text/xml;q=0.9, application/json;q=0.8, */*;q=0.5";

    private const int _maxEtagLength = 1024;

    /// <summary>
    /// Never throws, except <see cref="OperationCanceledException"/> when <paramref name="ct"/> is cancelled. Any other
    /// exception is Tokama's own failure on this feed and becomes the error <c>internal</c>.
    /// </summary>
    public async Task<FetchResult> FetchAsync(FeedRow row, CancellationToken ct)
    {
        var started = time.GetTimestamp();
        try
        {
            var result = await FetchCoreAsync(row, ct);
            return result with { Duration = time.GetElapsedTime(started) };
        }
#pragma warning disable CA1031 // One feed must not stop the others; the exception becomes a stored error kind.
        catch (Exception e) when (!(e is OperationCanceledException && ct.IsCancellationRequested))
#pragma warning restore CA1031
        {
            // Not the exception object and not its message: it can quote feed text or a URL.
            FetchLog.Failed(logger, row.Id, "fetch", e.GetType().Name, "", e.StackTrace ?? "");
            return FetchResult.Failed(ErrorKinds.Internal, time.GetUtcNow()) with { Duration = time.GetElapsedTime(started) };
        }
    }

    private async Task<FetchResult> FetchCoreAsync(FeedRow row, CancellationToken ct)
    {
        if (!Uri.TryCreate(row.Url, UriKind.Absolute, out var uri))
        {
            return FetchResult.Failed("invalid_url", time.GetUtcNow());
        }

        var settings = options.Value;
        var request = new SafeRequestOptions
        {
            Timeout = settings.RequestTimeout,
            MaxBodyBytes = settings.MaxBodyBytes,
            Accept = _accept,
            Home = row.Home,
            IfNoneMatch = row.Etag,
            IfModifiedSince = DateTimeOffset.TryParseExact(
                row.LastModified, "R", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var since) ? since : null,
        };

        var response = await http.GetAsync(uri, request, ct);
        var now = time.GetUtcNow();
        if (response.Error is { } error)
        {
            return FetchResult.Failed(ErrorKind(error), now);
        }

        var status = response.StatusCode!.Value;
        var carried = new FetchResult(FetchKind.Error, now)
        {
            StatusCode = (int)status,
            Etag = Etag(response.ETag),
            LastModified = response.LastModified?.ToUniversalTime().ToString("R", CultureInfo.InvariantCulture),
            MaxAge = CacheControl.MaxAge(response.CacheControl),
            RetryAfter = response.RetryAfter,
        };

        if (status == HttpStatusCode.NotModified)
        {
            return carried with { Kind = FetchKind.NotModified, PermanentUrl = response.PermanentUrl };
        }

        if (status == HttpStatusCode.Gone)
        {
            return carried with { Kind = FetchKind.Gone };
        }

        if (!response.IsSuccess)
        {
            return carried with { ErrorKind = ErrorKinds.Http((int)status) };
        }

        var parsed = parse(response.Body, response.ContentType, response.FinalUrl);
        if (parsed is null)
        {
            return carried with { ErrorKind = ErrorKinds.Parse };
        }

        var title = DbText.Clean(parsed.Title);
        return carried with
        {
            Kind = FetchKind.Fetched,
            PermanentUrl = response.PermanentUrl,
            Title = string.IsNullOrEmpty(title) ? null : title,
            SiteUrl = parsed.SiteUrl is { AbsoluteUri.Length: <= FetchSchedule.MaxUrlLength } site ? DbText.Clean(site.AbsoluteUri) : null,
            Items = ItemMapper.Map(parsed, now),
        };
    }

    private static string? Etag(string? etag) => etag is null ? null : DbText.Clean(etag) is { Length: > 0 and <= _maxEtagLength } clean ? clean : null;

    private static string ErrorKind(SafeHttpError error) => error switch
    {
        SafeHttpError.Blocked => "blocked",
        SafeHttpError.TooLarge => "too_large",
        SafeHttpError.Timeout => "timeout",
        SafeHttpError.TooManyRedirects => "too_many_redirects",
        SafeHttpError.InvalidUrl => "invalid_url",
        _ => "network",
    };
}
