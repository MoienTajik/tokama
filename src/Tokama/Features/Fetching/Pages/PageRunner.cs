using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.SafeHttp;
using Tokama.Shared.Text;

namespace Tokama.Features.Fetching.Pages;

/// <summary>
/// Reads the article pages of teaser feeds, one after another: at most one page at a time in the whole process. Each
/// request takes the host's turn after the feeds, and a page is asked for once. One caller at a time: the worker's loop.
/// </summary>
internal sealed partial class PageRunner(
    PageStore store, PageHosts hosts, HostThrottle throttle, SafeHttpClient http, TimeProvider time, ILogger<PageRunner> logger)
{
    private const int _atOnce = 10;
    private const int _maxPageBytes = 5 * 1024 * 1024;
    private const int _maxRobotsBytes = 512 * 1024;

    private static readonly TimeSpan _lease = TimeSpan.FromHours(1);
    private static readonly TimeSpan _again = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    /// <summary>Queues the pages of new reads, then reads up to 10 waiting pages.</summary>
    /// <returns>true when more pages may be waiting.</returns>
    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        var added = await store.AddNewAsync(ct);
        int read = 0, givenBack = 0;
        while (read + givenBack < _atOnce && await store.ClaimAsync(_lease, ct) is { } claim)
        {
            if (await ReadOneAsync(claim, ct))
            {
                read++;
            }
            else
            {
                givenBack++;
            }
        }

        var waiting = await store.CountWaitingAsync(ct);
        if (added + read + givenBack > 0 || waiting > 0)
        {
            LogPass(logger, added, read, givenBack, waiting);
        }

        return read + givenBack == _atOnce;
    }

    /// <returns>False when the page was given back.</returns>
    private async Task<bool> ReadOneAsync(WorkClaim claim, CancellationToken ct)
    {
        if (await store.LoadAsync(claim.Id, ct) is not { } row)
        {
            return true; // the item was deleted, and the row with it
        }

        var started = time.GetTimestamp();
        Result? result;
        try
        {
            result = await ReadAsync(row, ct);
        }
#pragma warning disable CA1031 // One page must not end the others.
        catch (Exception e) when (!IsShutdown(e, ct))
#pragma warning restore CA1031
        {
            LogError(claim.Id, e);
            result = new(ItemPageState.Failed);
        }

        if (result is not { } done)
        {
            await store.GiveBackAsync(claim, time.GetUtcNow() + _again, ct);
            return false;
        }

        await store.SaveAsync(claim, done.State, done.Text, ct);
        var took = (long)time.GetElapsedTime(started).TotalMilliseconds;
        LogRead(logger, claim.Id, done.State, done.Bytes, took);

        // A redirect led to a host whose robots.txt is not known. It is asked now, in a turn of its own, so that it is
        // obeyed before the next page that goes there.
        if (done.Reached is { } other && hosts.MayAsk(other, row.Feed))
        {
            try
            {
                await AskRobotsAsync(other, row, ct);
            }
#pragma warning disable CA1031 // One page must not end the others.
            catch (Exception e) when (!IsShutdown(e, ct))
#pragma warning restore CA1031
            {
                LogError(claim.Id, e);
            }
        }

        return true;
    }

    private static bool IsShutdown(Exception e, CancellationToken ct) => e is OperationCanceledException && ct.IsCancellationRequested;

    // No message: it can hold the address or text of the page.
    private void LogError(long itemId, Exception e) => LogFailed(logger, itemId, e.GetType().Name, e.StackTrace ?? "");

    /// <summary>Null when the host is busy: nothing of the page was asked for yet.</summary>
    private async Task<Result?> ReadAsync(PageRow row, CancellationToken ct)
    {
        if (!WebAddress.TryParse(row.Url, out var link) || !OwnSite.Is(link, row.FeedUrl, row.SiteUrl))
        {
            return new(ItemPageState.Failed);
        }

        if (!hosts.MayAsk(link, row.Feed))
        {
            return new(ItemPageState.Skipped);
        }

        var robots = await AskRobotsAsync(link, row, ct);
        if (robots != Robots.Allows)
        {
            return robots switch
            {
                Robots.Busy => null,
                Robots.Forbids => new(ItemPageState.Refused),
                _ => new(ItemPageState.Skipped),
            };
        }

        // Every other host name on the way is checked and counted before it gets a request.
        var at = link;
        ItemPageState? stopped = null;
        Uri? unknown = null;
        bool Follow(Uri next)
        {
            stopped = Stop(row, at, next);
            if (stopped is null && OwnSite.Name(next) != OwnSite.Name(at))
            {
                var rules = hosts.Find(next);
                if (rules?.Allows(next) == false)
                {
                    stopped = ReferenceEquals(rules, RobotsRules.Nothing) ? ItemPageState.Skipped : ItemPageState.Refused;
                }
                else
                {
                    hosts.Count(next, row.Feed);
                    unknown = rules is null ? next : unknown;
                }
            }

            at = next;
            return stopped is null;
        }

        if (await GetAsync(link, _maxPageBytes, "text/html, application/xhtml+xml;q=0.9", () => hosts.Count(link, row.Feed), Follow, ct) is not { } page)
        {
            return null;
        }

        var result = stopped is { } why ? new Result(why) : Judge(row, page);
        return result with { Reached = unknown };
    }

    /// <summary>Why a redirect from one address to the next is not followed; null when nothing stands against it.</summary>
    private ItemPageState? Stop(PageRow row, Uri from, Uri next) =>
        !OwnSite.Is(next, row.FeedUrl, row.SiteUrl) ? ItemPageState.Failed
        : OwnSite.Name(next) != OwnSite.Name(from) && !hosts.MayAsk(next, row.Feed) ? ItemPageState.Skipped
        : null;

    /// <summary>What the answer to the page's own request makes of it, and of the host that gave it.</summary>
    private Result Judge(PageRow row, SafeResponse page)
    {
        var bytes = page.Body.Length;
        // "Not now" is no "no": a 429 does not count against the feed. What limits the next requests is the quiet.
        if (page.StatusCode == HttpStatusCode.TooManyRequests)
        {
            hosts.TooMany(page.FinalUrl, row.Feed, page.RetryAfter);
            return new(ItemPageState.Skipped, Bytes: bytes);
        }

        var refused = page.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.PaymentRequired or HttpStatusCode.Forbidden
            or HttpStatusCode.UnavailableForLegalReasons;
        if (refused)
        {
            hosts.Refused(page.FinalUrl, row.Feed);
        }

        if (page.Error is not null)
        {
            return new(ItemPageState.Failed, Bytes: bytes);
        }

        if (refused)
        {
            return new(ItemPageState.Refused, Bytes: bytes);
        }

        if (page.StatusCode != HttpStatusCode.OK || !IsHtml(page.ContentType))
        {
            return new(ItemPageState.Failed, Bytes: bytes);
        }

        var content = PageText.Read(page.Body, page.ContentType);
        if (content.Text.Count(c => c == '\uFFFD') * 100 > content.Text.Length)
        {
            return new(ItemPageState.Failed, Bytes: bytes); // read in the wrong charset
        }

        var length = PlainText.Length(content.Text);
        return content.Paywalled ? new(ItemPageState.Paywalled, Bytes: bytes)
            : length < 500 || length < 2 * row.FeedTextLength ? new(ItemPageState.Short, Bytes: bytes)
            : new(ItemPageState.Kept, content.Text, bytes);
    }

    /// <summary>What robots.txt says, read once in 24 hours, or sooner after a 429 that names a time.</summary>
    private async Task<Robots> AskRobotsAsync(Uri url, PageRow row, CancellationToken ct)
    {
        if (hosts.Find(url) is not { } rules)
        {
            var address = new Uri(PageHosts.Origin(url) + "/robots.txt");

            // On the own site only, and to no host that is quiet or has had its requests. A redirect to another host name
            // counts for that host, as a page's does: its robots.txt is what a feed can send there as often as it likes.
            var at = address;
            ItemPageState? stopped = null;
            bool Follow(Uri next)
            {
                stopped = Stop(row, at, next);
                if (stopped is null && OwnSite.Name(next) != OwnSite.Name(at))
                {
                    hosts.Count(next, row.Feed);
                }

                at = next;
                return stopped is null;
            }

            if (await GetAsync(address, _maxRobotsBytes, "text/plain, */*;q=0.1", null, Follow, ct) is not { } file)
            {
                return Robots.Busy;
            }

            // Why this feed may not follow says nothing about the file, so nothing is kept for the other feeds. This feed
            // leaves the host alone for a day: else each of its pages would ask for the file again.
            if (stopped is not null)
            {
                hosts.Refused(url, row.Feed);
                return Robots.NotAsked;
            }

            // A host that a redirect led to said stop to Tokama.
            if (file.StatusCode == HttpStatusCode.TooManyRequests && OwnSite.Name(file.FinalUrl) != OwnSite.Name(url))
            {
                hosts.TooMany(file.FinalUrl, row.Feed, file.RetryAfter);
            }

            // 4xx: there is no file. 429, 5xx and every failure: nothing is allowed until the file is asked for again, which
            // after a 429 is when the site says.
            rules = file.IsSuccess ? RobotsRules.Parse(file.Body.Span)
                : file.StatusCode is { } status && (int)status is >= 400 and < 500 and not 429 ? RobotsRules.Everything
                : RobotsRules.Nothing;
            hosts.Keep(url, rules, file.StatusCode == HttpStatusCode.TooManyRequests ? PageHosts.QuietAfter429(file.RetryAfter) : null);
        }

        // An answer that could not be read is no "no" of the site: it must not count against the feed.
        return rules.Allows(url) ? Robots.Allows : ReferenceEquals(rules, RobotsRules.Nothing) ? Robots.NotAsked : Robots.Forbids;
    }

    /// <summary>One request in the host's turn. Null when the host is busy or a feed waits for it.</summary>
    /// <param name="sending">Run once the turn is ours, right before the request.</param>
    /// <param name="follow">Whether a redirect is followed. The turn and the gap are the first host's only.</param>
    private async Task<SafeResponse?> GetAsync(
        Uri url, int maxBytes, string accept, Action? sending, Func<Uri, bool> follow, CancellationToken ct)
    {
        using var turn = throttle.TryEnterForPage(url.IdnHost.ToLowerInvariant());
        if (turn is null)
        {
            return null;
        }

        if (turn.Wait > TimeSpan.Zero)
        {
            await Task.Delay(turn.Wait, time, ct);
        }

        sending?.Invoke();
        var options = new SafeRequestOptions { Timeout = _timeout, MaxBodyBytes = maxBytes, Accept = accept, Follow = follow };
        return await http.GetAsync(url, options, ct);
    }

    private static bool IsHtml(string? contentType) =>
        MediaTypeHeaderValue.TryParse(contentType, out var type)
        && type.MediaType is { } name
        && (name.Equals("text/html", StringComparison.OrdinalIgnoreCase) || name.Equals("application/xhtml+xml", StringComparison.OrdinalIgnoreCase));

    [LoggerMessage(Level = LogLevel.Information, Message = "Page of item {ItemId}: {State}, {Bytes} bytes, {DurationMs} ms")]
    private static partial void LogRead(ILogger logger, long itemId, ItemPageState state, int bytes, long durationMs);

    [LoggerMessage(Level = LogLevel.Information, Message = "Page pass: {Added} added, {Read} read, {GivenBack} given back, {Waiting} waiting")]
    private static partial void LogPass(ILogger logger, int added, int read, int givenBack, long waiting);

    [LoggerMessage(Level = LogLevel.Error, Message = "Page of item {ItemId} failed: {ErrorType}{StackTrace}")]
    private static partial void LogFailed(ILogger logger, long itemId, string errorType, string stackTrace);

    private enum Robots
    {
        Allows,
        Forbids,
        Busy,
        NotAsked,
    }

    /// <param name="Reached">A host that a redirect led to and whose robots.txt is not known.</param>
    private readonly record struct Result(ItemPageState State, string? Text = null, int Bytes = 0, Uri? Reached = null);
}
