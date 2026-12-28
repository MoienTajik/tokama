using Microsoft.Extensions.Logging;
using Tokama.Shared.SafeHttp;
using Tokama.Shared.Text;

namespace Tokama.Features.Icons;

/// <param name="Icon">Null when the site gave none that passes the check.</param>
/// <param name="Failed">Tokama's own failure, not the site's answer.</param>
internal sealed record IconResult(IconFile? Icon, int Requests, bool Failed = false);

/// <summary>One feed's icon: at most 3 requests in at most 20 seconds, all through <see cref="SafeHttpClient"/>. No database access.</summary>
internal sealed class IconFetcher(SafeHttpClient http, TimeProvider time, ILogger<IconFetcher> logger)
{
    /// <summary>A larger page is refused, not cut, so this is above what is read of it.</summary>
    private const int _maxPageBytes = 5 * 1024 * 1024;

    private const int _readPageBytes = 512 * 1024;

    private static readonly TimeSpan _perFeed = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan _perRequest = TimeSpan.FromSeconds(10);

    /// <summary>Never throws, except <see cref="OperationCanceledException"/> when <paramref name="ct"/> is cancelled.</summary>
    public async Task<IconResult> FetchAsync(long feedId, string feedUrl, string? siteUrl, CancellationToken ct)
    {
        var started = time.GetTimestamp();
        var requests = 0;

        async Task<SafeResponse?> GetAsync(Uri url, int maxBytes, string? accept)
        {
            var left = _perFeed - time.GetElapsedTime(started);
            if (left <= TimeSpan.Zero)
            {
                return null;
            }

            requests++;
            var options = new SafeRequestOptions { Timeout = left < _perRequest ? left : _perRequest, MaxBodyBytes = maxBytes, Accept = accept };
            return await http.GetAsync(url, options, ct);
        }

        try
        {
            // Without a site address: the feed's origin, never its path or query, which can hold a private token.
            if (!WebAddress.TryParse(siteUrl, out var site))
            {
                if (!WebAddress.TryParse(feedUrl, out var feed))
                {
                    return new(null, requests);
                }

                site = new Uri(feed.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped) + "/");
            }

            var page = await GetAsync(site, _maxPageBytes, "text/html, */*;q=0.1");
            if (page is null or { Error: SafeHttpError.Blocked or SafeHttpError.InvalidUrl })
            {
                return new(null, requests);
            }

            var candidates = page.IsSuccess
                ? IconLinks.Candidates(HtmlLinks.Read(page.Body, page.FinalUrl, _readPageBytes, IconLinks.IsIcon), page.FinalUrl)
                : [IconLinks.Favicon(page.FinalUrl)];
            foreach (var candidate in candidates)
            {
                var response = await GetAsync(candidate, IconCheck.MaxBytes, null);
                if (response is { IsSuccess: true } && IconCheck.Check(response.Body) is { } icon)
                {
                    return new(icon, requests);
                }
            }

            return new(null, requests);
        }
#pragma warning disable CA1031 // One feed must not hold back the others claimed with it.
        catch (Exception e) when (!(e is OperationCanceledException && ct.IsCancellationRequested))
#pragma warning restore CA1031
        {
            // Not the exception object and not its message: it can quote page text or a URL.
            IconsLog.Failed(logger, feedId, e.GetType().Name, e.StackTrace ?? "");
            return new(null, requests, Failed: true);
        }
    }
}
