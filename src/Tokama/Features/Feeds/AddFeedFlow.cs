using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tokama.Features.Feeds.Discovery;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.SafeHttp;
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

    /// <summary>
    /// The address is on the own network and not allowed yet; nothing was requested or stored.
    /// <see cref="AddOutcome.Host"/> is its host and port.
    /// </summary>
    AskHome,

    /// <summary>An address of the machine Tokama runs on.</summary>
    ThisMachine,

    /// <summary>Another address no feed can be at, such as a link-local one.</summary>
    NeverRead,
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
    FeedStore store, FeedDiscovery discovery, HomeHostCheck places, IOptions<FeedsOptions> options,
    ILogger<AddFeedFlow> logger)
{
    /// <summary>
    /// A site or feed address typed into the add box. <paramref name="allowed"/>: the owner was asked about it and
    /// allowed Tokama to read from that host on their own network.
    /// </summary>
    public Task<AddOutcome> AddAsync(string? input, bool allowed, CancellationToken ct) => RunAsync(input, null, allowed, ct);

    /// <summary>
    /// One feed chosen from a list of several, after <paramref name="input"/> was typed. Neither address that comes back
    /// from the browser is trusted: both are checked again, and the chosen one must be a feed itself. It is read from the
    /// own network only when it has the host and port of the typed address.
    /// </summary>
    public Task<AddOutcome> ChooseAsync(string? input, string? feedUrl, bool allowed, CancellationToken ct) =>
        RunAsync(input, feedUrl ?? "", allowed, ct);

    private async Task<AddOutcome> RunAsync(string? input, string? chosen, bool allowed, CancellationToken ct)
    {
        var outcome = await RunCoreAsync(input, chosen, allowed, ct);
        LogOutcome(logger, outcome.Kind, outcome.Requests);
        return outcome;
    }

    /// <param name="input">What the owner typed. A permission comes from this and from nothing else.</param>
    /// <param name="chosen">The feed chosen from a list, or null when the typed address is added.</param>
    /// <param name="allowed">The owner allowed the host of <paramref name="input"/> just now.</param>
    /// <param name="ct">Cancels the add.</param>
    private async Task<AddOutcome> RunCoreAsync(string? input, string? chosen, bool allowed, CancellationToken ct)
    {
        var (url, error) = FeedAddress.Parse(chosen ?? input);
        if (url is null)
        {
            return new AddOutcome { Kind = error == FeedAddressError.Empty ? AddKind.Empty : AddKind.Refused };
        }

        // A feed the system knows needs no request. A gone feed is not a shortcut: it has to answer again.
        var existing = await store.FindAsync(CanonicalUrl.ForFeed(url), ct);
        if (chosen is null && existing is { Status: not FeedStatus.Gone, AtHome: true })
        {
            return await SubscribeAsync(existing.Id, null, 0, ct);
        }

        // At the cap only a followed feed goes on. One at home that was typed without a scheme is stored as http, and
        // must stay possible to allow again.
        var full = existing is not { Followed: true } && await store.CountAsync(ct) >= options.Value.Max;
        if (full && (chosen is not null
            || await store.FindAsync(CanonicalUrl.ForFeed(FeedAddress.AtHome(input!, url)), ct) is not { Followed: true }))
        {
            return new AddOutcome { Kind = AddKind.AtCap };
        }

        HomeHost? home = null;
        if ((chosen is null ? url : FeedAddress.Parse(input).Url) is { } typed)
        {
            var place = await places.CheckAsync(typed, ct);
            if (full && place != HostPlace.Home)
            {
                return new AddOutcome { Kind = AddKind.AtCap };
            }

            if (place == HostPlace.Never && chosen is null)
            {
                return new AddOutcome { Kind = HomeHostCheck.NamesThisMachine(typed) ? AddKind.ThisMachine : AddKind.NeverRead };
            }

            if (place == HostPlace.Home)
            {
                var atHome = FeedAddress.AtHome(input!, typed);
                if (HomeHost.Of(atHome) is not { } host)
                {
                    return new AddOutcome { Kind = AddKind.Refused };
                }

                if (chosen is null && atHome != url)
                {
                    url = atHome;
                    existing = await store.FindAsync(CanonicalUrl.ForFeed(url), ct);
                }

                if (allowed || await store.IsAllowedAsync(host, ct))
                {
                    home = host;
                }
                else if (chosen is null)
                {
                    return new AddOutcome { Kind = AddKind.AskHome, Host = host.ToString() };
                }
            }
        }

        if (home is not null && !home.Matches(url))
        {
            home = null;
        }

        // Followed as it is only when the row already has the permission this add would give it, or neither has one.
        if (existing is { Status: not FeedStatus.Gone } && existing.AtHome == home is not null)
        {
            return await SubscribeAsync(existing.Id, null, 0, ct);
        }

        var found = chosen is null ? await discovery.DiscoverAsync(url, home, ct) : await discovery.FetchFeedAsync(url, home, ct);
        switch (found.Kind)
        {
            case DiscoveryKind.Found:
                var feed = found.Feed!;
                var row = await store.EnsureFeedAsync(CanonicalUrl.ForFeed(feed.Url), feed.Title, feed.SiteUrl, ct);
                // A page at home can link a public feed, which needs and gets no permission.
                return await SubscribeAsync(row.Id, home?.Matches(feed.Url) == true ? home : null, found.Requests, ct);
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

    private async Task<AddOutcome> SubscribeAsync(long feedId, HomeHost? allow, int requests, CancellationToken ct)
    {
        var result = await store.SubscribeAsync(feedId, allow, ct);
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
