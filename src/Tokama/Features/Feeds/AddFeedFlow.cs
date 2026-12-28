using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tokama.Features.Feeds.Discovery;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Text;

namespace Tokama.Features.Feeds;

public enum AddKind
{
    /// <summary>The feed is followed now. <see cref="AddOutcome.FeedId"/> is set.</summary>
    Added,

    /// <summary>It was followed already. <see cref="AddOutcome.FeedId"/> is set.</summary>
    AlreadyFollowing,

    /// <summary>The page links several feeds. <see cref="AddOutcome.Host"/> and <see cref="AddOutcome.Candidates"/> are set.</summary>
    Several,

    NotFound,
    Unreachable,
    Refused,

    /// <summary>The typed address sends more than an add reads.</summary>
    TooLarge,
    AtCap,
    Empty,
}

public sealed record AddOutcome
{
    public required AddKind Kind { get; init; }

    public long FeedId { get; init; }

    /// <summary>Requests made to other sites.</summary>
    public int Requests { get; init; }

    public string? Host { get; init; }

    public IReadOnlyList<FeedCandidate> Candidates { get; init; } = [];
}

/// <summary>
/// The add use case, from what the user typed to an outcome. The page maps the outcome to words.
/// </summary>
public sealed partial class AddFeedFlow(
    FeedStore store, FeedDiscovery discovery, IOptions<FeedsOptions> options, ILogger<AddFeedFlow> logger)
{
    /// <summary>A site or feed address typed into the add box.</summary>
    public Task<AddOutcome> AddAsync(string? input, CancellationToken ct) =>
        RunAsync(input, discovery.DiscoverAsync, ct);

    /// <summary>
    /// One feed chosen from a list of several. The address that comes back from the browser is not trusted: it is
    /// parsed and fetched again through SafeHttp, and it must be a feed itself.
    /// </summary>
    public Task<AddOutcome> ChooseAsync(string? feedUrl, CancellationToken ct) =>
        RunAsync(feedUrl, discovery.FetchFeedAsync, ct);

    private async Task<AddOutcome> RunAsync(
        string? input, Func<Uri, CancellationToken, Task<DiscoveryResult>> find, CancellationToken ct)
    {
        var outcome = await RunCoreAsync(input, find, ct);
        LogOutcome(logger, outcome.Kind, outcome.Requests);
        return outcome;
    }

    private async Task<AddOutcome> RunCoreAsync(
        string? input, Func<Uri, CancellationToken, Task<DiscoveryResult>> find, CancellationToken ct)
    {
        var (url, error) = FeedAddress.Parse(input);
        if (url is null)
        {
            return new AddOutcome { Kind = error == FeedAddressError.Empty ? AddKind.Empty : AddKind.Refused };
        }

        // A feed the system knows needs no request. A gone feed is not a shortcut: it has to answer again.
        var existing = await store.FindAsync(CanonicalUrl.ForFeed(url), ct);
        if (existing is { Status: not FeedStatus.Gone })
        {
            return await SubscribeAsync(existing.Id, 0, ct);
        }

        if (await store.CountAsync(ct) >= options.Value.Max)
        {
            return new AddOutcome { Kind = AddKind.AtCap };
        }

        var found = await find(url, ct);
        switch (found.Kind)
        {
            case DiscoveryKind.Found:
                var feed = found.Feed!;
                var row = await store.EnsureFeedAsync(CanonicalUrl.ForFeed(feed.Url), feed.Title, feed.SiteUrl, ct);
                if (row.Status == FeedStatus.Gone)
                {
                    await store.ReviveAsync(row.Id, ct); // this request just fetched it
                }

                return await SubscribeAsync(row.Id, found.Requests, ct);
            case DiscoveryKind.Several:
                return new AddOutcome
                {
                    Kind = AddKind.Several,
                    Requests = found.Requests,
                    Host = found.Host,
                    Candidates = found.Candidates,
                };
            case DiscoveryKind.Refused:
                return new AddOutcome { Kind = AddKind.Refused, Requests = found.Requests };
            case DiscoveryKind.TooLarge:
                return new AddOutcome { Kind = AddKind.TooLarge, Requests = found.Requests };
            case DiscoveryKind.Unreachable:
                return new AddOutcome { Kind = AddKind.Unreachable, Requests = found.Requests };
            default:
                return new AddOutcome { Kind = AddKind.NotFound, Requests = found.Requests };
        }
    }

    private async Task<AddOutcome> SubscribeAsync(long feedId, int requests, CancellationToken ct)
    {
        var result = await store.SubscribeAsync(feedId, ct);
        return result switch
        {
            SubscribeResult.Added => new AddOutcome { Kind = AddKind.Added, FeedId = feedId, Requests = requests },
            SubscribeResult.AlreadyFollowing => new AddOutcome { Kind = AddKind.AlreadyFollowing, FeedId = feedId, Requests = requests },
            _ => new AddOutcome { Kind = AddKind.AtCap, Requests = requests },
        };
    }

    // Never log an address: a feed address can carry a private token.
    [LoggerMessage(Level = LogLevel.Information, Message = "Feed add: {Outcome} after {Requests} requests")]
    private static partial void LogOutcome(ILogger logger, AddKind outcome, int requests);
}
