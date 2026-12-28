namespace Tokama.Features.Fetching.Pages;

/// <summary>The feed that a request is made for: its id, and its own address, which says whether a host is its own.</summary>
internal readonly record struct PageFeed(long Id, string Url);

/// <summary>
/// What is remembered about the sites that pages are read from. In memory, so a restart forgets it, and used by the one
/// loop of <see cref="PageWorker"/> only.
/// <para>robots.txt is kept by scheme, host and port for 24 hours. The count of page requests and the quiet after a
/// refusal are kept by <see cref="OwnSite.Name"/>, apart from the files: emptying the files never resets them. After a 429
/// to an own feed the site's <c>Retry-After</c> sets how long the own feeds wait, see <see cref="QuietAfter429"/>.</para>
/// <para>A host has two kinds of feeds: its <em>own</em>, whose address is on it, and the <em>others</em>, which
/// reach it only because they name it as their site, as any feed can. "Own" means that the host of the feed's address
/// matches, not that the site's owner controls the feed. Each kind has its own count, and the others cannot
/// quiet the host for its own. A 429 is about Tokama as a caller: one to an own feed quiets the host for all feeds, one to
/// another quiets it for the others. A 401, 402, 403 or 451 is about one page and quiets the host for the feed that got
/// it.</para>
/// </summary>
internal sealed class PageHosts(TimeProvider time)
{
    /// <summary>
    /// Page requests of one kind of feeds to one host in 24 hours. robots.txt counts only when a redirect takes it to
    /// another host name.
    /// </summary>
    public const int MaxRequests = 500;

    private static readonly TimeSpan _leastAfter429 = TimeSpan.FromHours(1);
    private static readonly TimeSpan _mostAfter429 = TimeSpan.FromHours(24);

    private const int _maxRuleBytes = 20_000_000;
    private const int _maxFiles = 10_000;

    private static readonly TimeSpan _day = TimeSpan.FromHours(24);

    private readonly Dictionary<string, (DateTimeOffset Until, RobotsRules Rules)> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Host> _hosts = new(StringComparer.Ordinal);
    private long _ruleBytes;
    private int _pruneAt = _maxFiles;

    /// <summary>What a site's <c>Retry-After</c> makes of a 429: within 1 and 24 hours, 24 hours when it says nothing.</summary>
    public static TimeSpan QuietAfter429(TimeSpan? retryAfter) =>
        retryAfter is not { } wait || wait > _mostAfter429 ? _mostAfter429
        : wait < _leastAfter429 ? _leastAfter429
        : wait;

    public static string Origin(Uri url) => url.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped).ToLowerInvariant();

    public RobotsRules? Find(Uri url) =>
        _files.TryGetValue(Origin(url), out var file) && file.Until > time.GetUtcNow() ? file.Rules : null;

    /// <param name="url">An address of the origin that the file is for.</param>
    /// <param name="rules">What the file says.</param>
    /// <param name="keptFor">When it is asked for again; 24 hours when null.</param>
    public void Keep(Uri url, RobotsRules rules, TimeSpan? keptFor = null)
    {
        var origin = Origin(url);
        if (_files.Remove(origin, out var old))
        {
            _ruleBytes -= old.Rules.Size;
        }

        if (_ruleBytes + rules.Size > _maxRuleBytes || _files.Count >= _maxFiles)
        {
            _files.Clear(); // the files are read again
            _ruleBytes = 0;
        }

        _files[origin] = (time.GetUtcNow() + (keptFor ?? _day), rules);
        _ruleBytes += rules.Size;
    }

    /// <summary>
    /// False while <see cref="TooMany"/> holds for the feed's kind, for 24 hours after <see cref="Refused"/> for the feed, and
    /// after <see cref="MaxRequests"/> requests of the kind.
    /// </summary>
    public bool MayAsk(Uri url, PageFeed feed)
    {
        var now = time.GetUtcNow();
        if (!_hosts.TryGetValue(OwnSite.Name(url), out var host))
        {
            return true;
        }

        var kind = host.KindOf(url, feed);
        return kind.QuietUntil <= now && (kind.CountUntil <= now || kind.Requests < MaxRequests)
            && !(host.Feeds.TryGetValue(feed.Id, out var until) && until > now);
    }

    /// <summary>One page request is being sent.</summary>
    public void Count(Uri url, PageFeed feed)
    {
        var kind = Of(url).KindOf(url, feed);
        var now = time.GetUtcNow();
        if (kind.CountUntil <= now)
        {
            kind.CountUntil = now + _day;
            kind.Requests = 0;
        }

        kind.Requests++;
    }

    /// <summary>
    /// The site answered 429 to a request of this feed: for 24 hours nothing is asked of it for the other feeds. When the
    /// feed is the host's own, nothing is asked for the own feeds either, for <see cref="QuietAfter429"/>. The others get no
    /// shorter quiet from the header: any feed can name a host as its site, and use up the site's limit again each time.
    /// </summary>
    public void TooMany(Uri url, PageFeed feed, TimeSpan? retryAfter)
    {
        var host = Of(url);
        var now = time.GetUtcNow();
        host.Other.QuietUntil = now + _day;
        if (OwnSite.IsOn(url, feed.Url))
        {
            host.Own.QuietUntil = now + QuietAfter429(retryAfter);
        }
    }

    /// <summary>The site said no to a page of this feed: nothing is asked of it for this feed for 24 hours.</summary>
    public void Refused(Uri url, PageFeed feed) => Of(url).Feeds[feed.Id] = time.GetUtcNow() + _day;

    private Host Of(Uri url)
    {
        var name = OwnSite.Name(url);
        if (_hosts.TryGetValue(name, out var host))
        {
            return host;
        }

        // Entries that hold nothing any more go now and then. The rest is bounded by the requests of a day.
        if (_hosts.Count >= _pruneAt)
        {
            var now = time.GetUtcNow();
            foreach (var old in _hosts.Where(h => h.Value.Own.IsOver(now) && h.Value.Other.IsOver(now) && h.Value.Feeds.Values.All(u => u <= now)).Select(h => h.Key).ToList())
            {
                _hosts.Remove(old);
            }

            _pruneAt = Math.Max(_maxFiles, _hosts.Count * 2);
        }

        return _hosts[name] = new Host();
    }

    private sealed class Host
    {
        public Kind Own { get; } = new();

        public Kind Other { get; } = new();

        /// <summary>Until when the host is quiet for one feed, by the feed's id.</summary>
        public Dictionary<long, DateTimeOffset> Feeds { get; } = [];

        public Kind KindOf(Uri url, PageFeed feed) => OwnSite.IsOn(url, feed.Url) ? Own : Other;
    }

    /// <summary>The count and the quiet of one kind of feeds.</summary>
    private sealed class Kind
    {
        public DateTimeOffset CountUntil { get; set; }

        public int Requests { get; set; }

        public DateTimeOffset QuietUntil { get; set; }

        public bool IsOver(DateTimeOffset now) => CountUntil <= now && QuietUntil <= now;
    }
}
